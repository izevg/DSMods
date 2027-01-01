using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class NestedInteractorTests
{
    private delegate bool Hook(
        Interactor? who,
        bool hit,
        RaycastHit h,
        PlayerHands? hands,
        out string? prompt,
        out Func<string>? act
    );

    private static readonly MethodInfo Original = AccessTools.DeclaredMethod(
        typeof(GameInteract),
        nameof(GameInteract.Hook)
    );
    private static Hook? s_hook;
    private static PriceTag? s_target;
    private static PriceTag? s_inner;
    private static (string Id, int Count, string Name) s_nested;
    private static bool s_throw;

    [Fact]
    public void InstalledHookDisplaysOuterAndInnerPriceTagsWithTheirOwnCounts()
    {
        using var journey = new ShelfJourney();

        var outer = journey.Look();

        Assert.Equal(("outer", 2, "Outer label"), outer);
        Assert.Equal(("inner", 1, "Inner label"), s_nested);
    }

    [Fact]
    public void InstalledHookRestoresOuterProductWhenProviderThrowsAfterNestedInteraction()
    {
        using var journey = new ShelfJourney();
        s_throw = true;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            journey.Look()
        );

        Assert.Equal("shelf provider interrupted enumeration", error.Message);
        Assert.Equal("outer", GameInteract.LookAtProductId);
        Assert.Equal(("inner", 1, "Inner label"), s_nested);
    }

    private static bool Enumerate(ShelfSlot __0, ref List<ShelfItem> __result)
    {
        if (ReferenceEquals(__0, s_inner?.slot))
        {
            __result = [Item("inner"), Item("outer")];
            return false;
        }

        PriceTag? previous = s_target;
        s_target = s_inner;
        try
        {
            s_nested = Invoke(s_hook!);
        }
        finally
        {
            s_target = previous;
        }

        if (s_throw)
        {
            throw new InvalidOperationException("shelf provider interrupted enumeration");
        }

        __result = [Item("outer"), Item("outer"), Item("inner")];
        return false;
    }

    private static (string Id, int Count, string Name) Invoke(Hook hook)
    {
        _ = hook(null, false, default, null, out _, out _);
        return (GameInteract.LookAtProductId, GameInteract.LookAtCount, GameInteract.LookAtName);
    }

    private static ShelfItem Item(string id)
    {
        var item = FakeUnityObject.CreateLive<ShelfItem>();
        item.product = FakeUnityObject.CreateLive<Product>();
        item.product.data = FakeUnityObject.CreateLive<ProductData>();
        item.product.data.id = id;
        return item;
    }

    private static PriceTag Tag(string id)
    {
        PriceTag tag = FakeUnityObject.CreateLive<PriceTag>();
        tag.slot = FakeUnityObject.CreateLive<ShelfSlot>();
        tag.productId = id;
        return tag;
    }

    private static GameInteract.Target FindTag(bool _, RaycastHit __) =>
        new() { priceTag = s_target };

    private static void IgnoreInput(Interactor _) { }

    private static IEnumerable<CodeInstruction> Seam(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo find = AccessTools.DeclaredMethod(typeof(GameInteract), "Find");
        MethodInfo fill = AccessTools.DeclaredMethod(typeof(GameInteract), "HoldToFill");
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(find))
            {
                instruction.ReplaceWithCall(FindTag);
            }
            else if (instruction.Calls(fill))
            {
                instruction.ReplaceWithCall(IgnoreInput);
            }

            yield return instruction;
        }
    }

    private sealed class ShelfJourney : IDisposable
    {
        private readonly ShopGame _previousShop = GameInteract.game;
        private readonly string _previousPrompt = GameInteract.LastPrompt;
        private readonly string _previousHint = GameInteract.ZoneHint;
        private readonly (string Id, int Count, string Name) _previous = (
            GameInteract.LookAtProductId,
            GameInteract.LookAtCount,
            GameInteract.LookAtName
        );
        private readonly ExactPatchScope _provider = new("tests.customitems.nested-shelf");
        private readonly ExactPatchScope _native = new("tests.interactor.native-seams");
        private readonly ManagedPatchCompilation _compilation;
        private readonly PatchLease? _local;
        private readonly Hook _wrapper;

        internal ShelfJourney()
        {
            var catalogue = new Catalogue();
            catalogue.Add(new CatalogueItem { id = "outer", titleEn = "Outer label" });
            catalogue.Add(new CatalogueItem { id = "inner", titleEn = "Inner label" });
            GameInteract.game = FakeUnityObject.CreateLive<ShopGame>();
            GameInteract.game.state = new GameState { catalogue = catalogue };
            s_target = Tag("outer");
            s_inner = Tag("inner");
            _provider.Patch(
                AccessTools.DeclaredMethod(
                    typeof(SlotPlacer),
                    nameof(SlotPlacer.Items),
                    [typeof(ShelfSlot)]
                ),
                prefix: new HarmonyMethod(typeof(NestedInteractorTests), nameof(Enumerate))
            );
            _compilation = new ManagedPatchCompilation(Original);
            _native.Patch(
                Original,
                transpiler: new HarmonyMethod(typeof(NestedInteractorTests), nameof(Seam))
            );
            _local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), Original);
            s_hook = _wrapper = _compilation.GetWrapper<Hook>();
        }

        internal (string Id, int Count, string Name) Look() => Invoke(_wrapper);

        public void Dispose()
        {
            _local?.Dispose();
            _native.Dispose();
            _compilation.Dispose();
            _provider.Dispose();
            GameInteract.game = _previousShop;
            GameInteract.LastPrompt = _previousPrompt;
            GameInteract.ZoneHint = _previousHint;
            (GameInteract.LookAtProductId, GameInteract.LookAtCount, GameInteract.LookAtName) =
                _previous;
            s_hook = null;
            s_target = null;
            s_inner = null;
            s_nested = default;
            s_throw = false;
        }
    }
}
