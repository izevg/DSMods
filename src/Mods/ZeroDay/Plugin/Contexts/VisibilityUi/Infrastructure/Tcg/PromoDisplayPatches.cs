using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class PromoDisplayPatches
{
    private static PriceyAvailability? s_availability;

    [ThreadStatic]
    private static Init? s_initializing;

    internal sealed class Init(Init? previous, TcgGame? prior)
    {
        internal Init? Previous { get; } = previous;
        internal TcgGame? Prior { get; } = prior;
        internal TcgGame? Created { get; set; }
    }

    internal static void BeforeInit(out Init __state)
    {
        __state = new Init(s_initializing, TcgGame.Instance);
        s_initializing = __state;
    }

    internal static void EndInit(Init? __state)
    {
        if (__state is not null && ReferenceEquals(s_initializing, __state))
        {
            s_initializing = __state.Previous;
        }
    }

    internal static void AfterInit(ShopGame g, Init? __state, bool __runOriginal)
    {
        if (
            __runOriginal
            && __state is { Created: { } created }
            && !ReferenceEquals(created, __state.Prior)
        )
        {
            Publish(g, created);
        }
    }

    internal static void Publish(ShopGame g, TcgGame tcg)
    {
        if (
            !VisibilityUiModule.CanPatch
            || tcg == null
            || g == null
            || tcg.collection is null
            || !ReferenceEquals(tcg, TcgGame.Instance)
            || !ReferenceEquals(tcg.game, g)
            || g.state?.catalogue is null
        )
        {
            return;
        }

        s_availability?.Dispose();
        s_availability = new(tcg, g, g.state);
        s_availability.Refresh();
    }

    internal static List<CodeInstruction> TrackInit(IEnumerable<CodeInstruction> incoming) =>
        PatchInstructions.Rewrite(
            incoming,
            VisibilityUiModule.Admission,
            nameof(TrackInit),
            RewriteInit
        );

    private static List<CodeInstruction> RewriteInit(List<CodeInstruction> body)
    {
        MethodInfo addComponent = AccessTools.DeclaredMethod(
            typeof(GameObject),
            nameof(GameObject.AddComponent),
            Type.EmptyTypes,
            [typeof(TcgGame)]
        );
        int add = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(addComponent),
            "TCG initialization component"
        );
        PatchInstructions.RequireStraightLine(body, add, add + 1, "TCG initialization component");
        body.InsertRange(add + 1, [new(OpCodes.Dup), PatchInstructions.Call(TrackCreated)]);
        return body;
    }

    private static void TrackCreated(TcgGame created)
    {
        if (s_initializing is { } init)
        {
            init.Created = created;
        }
    }

    internal static void AfterDestroy(TcgGame __instance)
    {
        if (s_availability is { } owned && ReferenceEquals(owned.Owner, __instance))
        {
            Deactivate();
        }
    }

    internal static void Deactivate()
    {
        PriceyAvailability? previous = s_availability;
        s_availability = null;
        previous?.Dispose();
    }

    internal static void AfterAdd(Catalogue __instance, CatalogueItem? i)
    {
        if (s_availability is { IsCurrent: true } owned && owned.IsRegistration(__instance, i))
        {
            owned.Refresh();
        }
    }

    internal static List<CodeInstruction> OnSold(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            VisibilityUiModule.Admission,
            nameof(OnSold),
            RewriteSale
        );

    private static List<CodeInstruction> RewriteSale(List<CodeInstruction> body)
    {
        MethodInfo pricey = AccessTools.DeclaredMethod(
            typeof(TcgSingles),
            nameof(TcgSingles.IsPricey)
        );
        MethodInfo changed = AccessTools.DeclaredMethod(typeof(Action), nameof(Action.Invoke));
        int eligibility = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(pricey),
            "TCG sale eligibility"
        );
        int notification = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(changed),
            "TCG sale notification"
        );
        PatchInstructions.Require(notification > eligibility, "TCG sale order");
        body[notification].ReplaceWithCall(Notify);
        PatchInstructions.InsertBefore(body, notification, new CodeInstruction(OpCodes.Ldarg_0));
        body[eligibility].ReplaceWithCall(IsPricey);
        PatchInstructions.InsertBefore(body, eligibility, new CodeInstruction(OpCodes.Ldarg_0));
        return body;
    }

    internal static List<CodeInstruction> OnDayStarted(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            VisibilityUiModule.Admission,
            nameof(OnDayStarted),
            RewriteDay
        );

    private static List<CodeInstruction> RewriteDay(List<CodeInstruction> body)
    {
        MethodInfo open = AccessTools.DeclaredMethod(
            typeof(TcgSingles),
            nameof(TcgSingles.SetPriceyOpen)
        );
        int update = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(open),
            "TCG daily availability"
        );
        body[update].ReplaceWithCall(OpenForNewDay);
        PatchInstructions.InsertBefore(body, update, new CodeInstruction(OpCodes.Ldarg_0));
        return body;
    }

    private static bool IsPricey(CatalogueItem item, TcgGame owner)
    {
        if (Current(owner) is not { } availability)
        {
            return TcgSingles.IsPricey(item);
        }

        if (TcgSingles.IsPricey(item))
        {
            availability.Refresh();
        }

        return false;
    }

    private static void Notify(Action observer, TcgGame owner)
    {
        Current(owner)?.Refresh();
        observer();
    }

    private static void OpenForNewDay(Catalogue catalogue, bool open, TcgGame owner)
    {
        if (Current(owner) is { } availability)
        {
            availability.Refresh();
        }
        else
        {
            TcgSingles.SetPriceyOpen(catalogue, open);
        }
    }

    private static PriceyAvailability? Current(TcgGame owner) =>
        s_availability is { IsCurrent: true } availability
        && ReferenceEquals(availability.Owner, owner)
            ? availability
            : null;

    private sealed class PriceyAvailability(TcgGame owner, ShopGame shop, GameState state)
        : IDisposable
    {
        private const string Collector = "collector";
        private readonly Catalogue _catalogue = state.catalogue;
        private readonly Dictionary<CatalogueItem, float> _closed = [];

        internal TcgGame Owner => owner;

        internal bool IsCurrent =>
            VisibilityUiModule.CanPatch
            && owner != null
            && shop != null
            && ReferenceEquals(TcgGame.Instance, owner)
            && ReferenceEquals(owner.game, shop)
            && ReferenceEquals(shop.state, state)
            && ReferenceEquals(state.catalogue, _catalogue);

        internal bool IsRegistration(Catalogue catalogue, CatalogueItem? item) =>
            ReferenceEquals(catalogue, _catalogue)
            && TcgSingles.IsPricey(item)
            && TcgSingles.IsSingle(item!.id)
            && ReferenceEquals(_catalogue.Get(item.id), item);

        internal void Refresh()
        {
            var recognized = new HashSet<string>(StringComparer.Ordinal);
            foreach (TcgSet set in TcgSet.LoadShipped())
            {
                if (set is null || !ReferenceEquals(TcgSet.Load(set.id), set))
                {
                    continue;
                }

                foreach (TcgPull pull in set.AllVersions())
                {
                    string id = TcgSingles.Id(pull);
                    if (
                        ReferenceEquals(set.Card(pull.card.id), pull.card)
                        && _catalogue.Get(id) is { } item
                        && string.Equals(item.id, id, StringComparison.Ordinal)
                        && TcgSingles.IsPricey(item)
                    )
                    {
                        recognized.Add(id);
                    }
                }
            }

            owner.priceySoldToday = PriceySingles.CountToday(
                state.sales,
                state.Day,
                static sale => sale?.day ?? int.MinValue,
                sale => recognized.Contains(sale.productId)
            );
            if (PriceySingles.IsOpen(owner.priceySoldToday))
            {
                Dispose();
                return;
            }

            float nativeAppeal = TcgSingles.PriceyAppeal[Collector];
            foreach (string id in recognized)
            {
                Close(_catalogue.Get(id), nativeAppeal);
            }
        }

        private void Close(CatalogueItem? item, float nativeAppeal)
        {
            if (
                TcgSingles.IsPricey(item)
                && item!.appeal.TryGetValue(Collector, out float appeal)
                && appeal == nativeAppeal
            )
            {
                _closed.TryAdd(item, appeal);
                item.appeal[Collector] = 0f;
            }
        }

        public void Dispose()
        {
            foreach (KeyValuePair<CatalogueItem, float> entry in _closed)
            {
                CatalogueItem item = entry.Key;
                if (
                    ReferenceEquals(_catalogue.Get(item.id), item)
                    && item.appeal.TryGetValue(Collector, out float appeal)
                    && appeal == 0f
                )
                {
                    item.appeal[Collector] = entry.Value;
                }
            }

            _closed.Clear();
        }
    }
}
