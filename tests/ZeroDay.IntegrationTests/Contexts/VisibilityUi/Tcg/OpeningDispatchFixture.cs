using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal sealed class OpeningDispatchFixture : IDisposable
{
    private static readonly MethodInfo Promo = AccessTools.DeclaredMethod(
        typeof(TcgGame),
        nameof(TcgGame.OpenPromo)
    );
    private static readonly MethodInfo Start = AccessTools.DeclaredMethod(
        typeof(TcgGame),
        nameof(TcgGame.StartOpening)
    );
    private static readonly MethodInfo Held = AccessTools.DeclaredMethod(
        typeof(TcgGame),
        nameof(TcgGame.OpenHeldPack)
    );
    internal static readonly MethodInfo Build = AccessTools.DeclaredMethod(
        typeof(TcgPackOpening),
        nameof(TcgPackOpening.Build)
    );
    private readonly ExactPatchScope _native = new("tests.tcg.native-shim");
    private readonly ExactPatchScope _foreign = new("tests.tcg.foreign");
    private readonly ManagedPatchCompilation _promo;
    private readonly ManagedPatchCompilation _start;
    private readonly ManagedPatchCompilation _held;
    private readonly ManagedPatchCompilation _build;
    private readonly IDisposable _engine;
    private readonly PatchLease _module;
    private readonly TcgSet? _earlierSet;
    private readonly ProductData? _earlierData;
    private readonly ProductData? _earlierWorld;
    private readonly string _productId;
    private readonly Func<string, int>? _previousInCases;
    private readonly Engine _fixture;

    internal TcgSet Set { get; } = new() { id = TcgSet.Shipped[0], cardsPerPack = 2 };
    internal TcgGame Tcg { get; } = FakeUnityObject.CreateLive<TcgGame>();
    internal TcgCollection Collection => Tcg.collection;
    internal ShopGame Shop => Tcg.game;
    internal TcgPackOpening? Active => _fixture.Active;
    internal CursorLockMode Cursor => _fixture.CursorMode;
    internal int BeginCalls => _fixture.BeginCalls;
    internal int WaitCalls => _fixture.WaitCalls;
    internal bool? NestedStart => _fixture.NestedStart;
    internal OpeningGameCalls Stock
    {
        set => _fixture.Stock = value;
    }
    internal bool RejectBegin
    {
        set => _fixture.RejectBegin = value;
    }

    internal OpeningDispatchFixture(bool foreignFirst = true, string? substitution = null)
    {
        _promo = new ManagedPatchCompilation(Promo);
        _start = new ManagedPatchCompilation(Start);
        _held = new ManagedPatchCompilation(Held);
        _build = new ManagedPatchCompilation(Build);
        _fixture = new Engine(_start, _build);
        _engine = OpeningGameCalls.UseForTest(_fixture);
        Tcg.game = FakeUnityObject.CreateLive<ShopGame>();
        Tcg.game.state = new GameState();
        Tcg.collection = new TcgCollection();
        _productId = TcgCatalogue.PackId(Set);
        _previousInCases = TcgCollection.InCases;
        TcgCollection.InCases = null;
        _earlierSet = TcgSet.cache.GetValueOrDefault(Set.id);
        _earlierData = TcgGame.productData.GetValueOrDefault(_productId);
        _earlierWorld = ShopWorld.Extra.GetValueOrDefault(_productId);
        InstallData();
        _native.Patch(
            Build,
            transpiler: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(StubBuild))
        );
        if (foreignFirst)
        {
            InstallNativeOverlay();
            InstallSubstitution(substitution);
        }

        _module = VisibilityPatchFixture.Install(Promo, Start, Held, Build);
        if (!foreignFirst)
        {
            InstallNativeOverlay();
            InstallSubstitution(substitution);
        }

        // The offline patch compiler emits wrappers without installing detours.
        _native.Patch(
            Promo,
            transpiler: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(LinkPromoStart))
        );
    }

    private void InstallData()
    {
        var rarity = new TcgRarity { id = "C" };
        Set.rarities.Add(rarity);
        Set.cards.Add(new TcgCardDef { id = "opening_a", rarity = rarity });
        Set.cards.Add(new TcgCardDef { id = "opening_b", rarity = rarity });
        foreach (TcgCardDef card in Set.cards)
        {
            Set.byId.Add(card.id, card);
        }
        Set.slots.Add(
            new TcgPackSlot { count = 2, table = [new TcgSlotEntry { rarity = "C", w = 1 }] }
        );
        TcgSet.cache[Set.id] = Set;
        ProductData data = FakeUnityObject.CreateLive<ProductData>();
        data.id = _productId;
        data.format = ProductFormat.TcgPack;
        ShopWorld.Extra[_productId] = TcgGame.productData[_productId] = data;
    }

    private void InstallNativeOverlay() =>
        _native.Patch(
            Start,
            transpiler: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(StubOverlay))
        );

    internal void InstallHeldSeams()
    {
        _native.Patch(
            Held,
            transpiler: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(StubHeldRead))
        );
    }

    private static IEnumerable<CodeInstruction> StubBuild(IEnumerable<CodeInstruction> _) =>
        [new CodeInstruction(OpCodes.Ret)];

    private static Product? ReadHeldProduct(PlayerHands hands) =>
        OpeningGameCalls.Current.HeldProduct(hands);

    private static IEnumerable<CodeInstruction> StubHeldRead(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo held = AccessTools.DeclaredPropertyGetter(
            typeof(PlayerHands),
            nameof(PlayerHands.HeldProduct)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(held))
            {
                instruction.ReplaceWithCall(ReadHeldProduct);
            }
            yield return instruction;
        }
    }

    internal void VetoStart() =>
        _foreign.Patch(
            Start,
            prefix: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(Veto))
        );

    private static bool Veto() => false;

    internal void AcceptProviderStart() =>
        _foreign.Patch(
            Start,
            prefix: new HarmonyMethod(typeof(OpeningDispatchFixture), nameof(AcceptStart))
        );

    private static bool AcceptStart(ref bool __result)
    {
        __result = true;
        return false;
    }

    private void InstallSubstitution(string? argument)
    {
        if (argument is not null)
        {
            _foreign.Patch(
                Start,
                prefix: new HarmonyMethod(typeof(OpeningDispatchFixture), argument)
                {
                    priority = Priority.First,
                }
            );
        }
    }

    internal static void ReplaceSource(ref string source) => source = "provider_changed";

    internal static void ReplaceSet(ref string setId) => setId = TcgSet.Shipped[1];

    internal static void StartNested(TcgGame __instance, string setId, string source)
    {
        if (
            string.Equals(source, "promo", StringComparison.Ordinal)
            && OpeningGameCalls.Current is Engine engine
        )
        {
            engine.NestedStart = engine.Start(__instance, setId, "nested");
        }
    }

    private static IEnumerable<CodeInstruction> StubOverlay(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo overlay = AccessTools.DeclaredMethod(
            typeof(TcgOverlay),
            nameof(TcgOverlay.Ensure)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(overlay))
            {
                instruction.opcode = OpCodes.Nop;
                instruction.operand = null;
            }

            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> LinkPromoStart(
        IEnumerable<CodeInstruction> incoming
    )
    {
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(Start))
            {
                instruction.ReplaceWithCall(RunStart);
            }

            yield return instruction;
        }
    }

    private static bool RunStart(TcgGame owner, string setId, string source, int? seed) =>
        ((Engine)OpeningGameCalls.Current).StartWithSeed(owner, setId, source, seed);

    internal bool Open() => OpenPromo(Set.id);

    internal bool OpenPromo(string? setId) =>
        _promo.GetWrapper<Func<TcgGame, string?, bool>>()(Tcg, setId);

    internal bool OpenHeld() => _held.GetWrapper<Func<TcgGame, bool>>()(Tcg);

    internal bool StartIndependent() => _fixture.Start(Tcg, Set.id, "provider");

    internal void EnableOpening()
    {
        Shop.cam = FakeUnityObject.CreateLive<Camera>();
        Collection.GivePromo(Set.id, 1);
    }

    public void Dispose()
    {
        _module.Dispose();
        _foreign.Dispose();
        _native.Dispose();
        _build.Dispose();
        _held.Dispose();
        _start.Dispose();
        _promo.Dispose();
        _engine.Dispose();
        Restore(TcgSet.cache, Set.id, _earlierSet);
        Restore(TcgGame.productData, _productId, _earlierData);
        Restore(ShopWorld.Extra, _productId, _earlierWorld);
        TcgCollection.InCases = _previousInCases;
    }

    private static void Restore<T>(Dictionary<string, T> entries, string id, T? old)
        where T : class
    {
        if (old is null)
        {
            entries.Remove(id);
        }
        else
        {
            entries[id] = old;
        }
    }

    private sealed class Engine(ManagedPatchCompilation start, ManagedPatchCompilation build)
        : OpeningGameCalls
    {
        private TcgPackOpening? _active;
        internal int BeginCalls { get; private set; }
        internal int WaitCalls { get; private set; }
        internal bool? NestedStart { get; set; }
        internal bool RejectBegin { get; set; }
        internal OpeningGameCalls? Stock { get; set; }

        internal override TcgPackOpening? Active => _active;
        internal override CursorLockMode CursorMode { get; set; } = CursorLockMode.Locked;
        internal override bool CursorVisible { get; set; }

        internal override bool Start(TcgGame owner, string setId, string source) =>
            StartWithSeed(owner, setId, source, 10);

        internal bool StartWithSeed(TcgGame owner, string setId, string source, int? seed) =>
            start.GetWrapper<Func<TcgGame, string, string, int?, bool>>()(
                owner,
                setId,
                source,
                seed
            );

        internal override void SetModal(ShopGame shop, bool modal)
        {
            AccessTools
                .DeclaredPropertySetter(typeof(ShopGame), nameof(ShopGame.Modal))
                .Invoke(shop, [modal]);
            CursorVisible = modal;
            CursorMode = modal ? CursorLockMode.None : CursorLockMode.Locked;
        }

        internal override TcgPackOpening? Begin(
            TcgSet set,
            List<TcgPull> pulls,
            Camera cam,
            ProductData data,
            Action<List<TcgPull>> onDone
        )
        {
            BeginCalls++;
            if (RejectBegin)
            {
                return null;
            }

            var opening = FakeUnityObject.CreateLive<TcgPackOpening>();
            opening.set = set;
            opening.cam = cam;
            build.GetWrapper<Action<TcgPackOpening, ProductData>>()(opening, data);

            _active = opening;
            return _active;
        }

        internal override Product? HeldProduct(PlayerHands hands) => Stock!.HeldProduct(hands);

        internal override Product? ProductOf(Carryable carryable) => Stock!.ProductOf(carryable);

        internal override Carryable? PlacePack(PlayerHands hands) => Stock!.PlacePack(hands);

        internal override void GrabPack(Carryable carryable, Transform? parent) =>
            Stock!.GrabPack(carryable, parent);

        internal override HeldGeometry ReadGeometry(Carryable carryable) =>
            Stock!.ReadGeometry(carryable);

        internal override void RestoreGeometry(Carryable carryable, HeldGeometry geometry) =>
            Stock!.RestoreGeometry(carryable, geometry);

        internal override void Consume(
            Carryable carryable,
            ShopGame game,
            string id,
            string title
        ) => Stock!.Consume(carryable, game, id, title);

        internal override bool Wait(MonoBehaviour owner, IEnumerator wait)
        {
            WaitCalls++;
            return true;
        }

        internal override void Finish(TcgPackOpening opening)
        {
            if (ReferenceEquals(_active, opening))
            {
                _active = null;
            }
        }
    }
}
