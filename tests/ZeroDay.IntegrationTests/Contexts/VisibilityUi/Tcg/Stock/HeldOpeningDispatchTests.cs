using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class HeldOpeningDispatchTests
{
    private static readonly MethodInfo Placement = AccessTools.DeclaredMethod(
        typeof(PlayerHands),
        nameof(PlayerHands.PlaceHeldAt)
    );
    private static StockScene? s_scene;

    [Theory]
    [InlineData("veto")]
    [InlineData("null")]
    public void PlacementWithoutAdvancePreservesThePackAndCardBalances(string fault)
    {
        using var scene = new StockScene(fault);

        Assert.False(scene.Open());

        scene.AssertUnspent();
    }

    [Fact]
    public void ThrowBetweenReleaseAndHandAdvanceRepairsTheOriginalHeldPack()
    {
        using var scene = new StockScene("partial");

        var error = Assert.Throws<InvalidOperationException>(() => scene.Open());

        Assert.Equal("partial placement", error.Message);
        scene.AssertUnspent();
    }

    [Fact]
    public void ThrowAfterVerifiedAdvanceKeepsBothTheCardCreditAndStockDebit()
    {
        using var scene = new StockScene("advanced");

        var error = Assert.Throws<InvalidOperationException>(() => scene.Open());

        Assert.Equal("after advance", error.Message);
        scene.AssertCommitted();
        Assert.False(scene.Opening.Shop.Modal);
    }

    [Fact]
    public void SubstitutedPlacementReturnQuarantinesTheDebitBeforeDestroyingEitherObject()
    {
        using var scene = new StockScene("substitute");

        Assert.Throws<InvalidOperationException>(() => scene.Open());

        Assert.Empty(scene.Opening.Collection.owned);
        Assert.Equal(0, scene.Consumed);
        Assert.False(scene.Open());
    }

    [Theory]
    [InlineData("cards")]
    [InlineData("hands")]
    [InlineData("format")]
    public void PlacementPostfixCannotCommitAnInvalidCreditOrStockIdentity(string fault)
    {
        using var scene = new StockScene(fault);

        Assert.False(scene.Open());

        Assert.Equal(0, scene.Consumed);
        Assert.Empty(scene.Opening.Collection.owned);
        Assert.Empty(scene.Opening.Collection.fresh);
        Assert.Empty(scene.Opening.Collection.recent);
        Assert.Equal(0, scene.Opening.Collection.packsOpened);
        Assert.Equal(0, scene.Opening.WaitCalls);
        Assert.False(scene.Opening.Shop.Modal);
        scene.AssertQuarantined();
    }

    [Fact]
    public void ObserverFaultPreservesTheCommittedHeldStockAndClearsOwnedUi()
    {
        using var scene = new StockScene("normal");
        scene.Opening.Tcg.Changed += static () => throw new InvalidOperationException("observer");

        var error = Assert.Throws<InvalidOperationException>(() => scene.Open());

        Assert.Equal("observer", error.Message);
        scene.AssertCommitted();
        Assert.False(scene.Opening.Shop.Modal);
    }

    [Fact]
    public void BuildVetoDoesNotHandOffUiOrPlaceAReservedPack()
    {
        using var scene = new StockScene("normal");
        scene.VetoBuild();

        Assert.False(scene.Open());

        scene.AssertUnspent();
    }

    [Fact]
    public void ShippingOpenHeldPackKeepsThePackWhenItsSetIsUnavailable()
    {
        const string setId = "__missing_held_set__";
        using var scene = new StockScene("normal");
        scene.SetHeldPackId($"tcg_{setId}_pack");
        TcgSet.cache.Add(setId, null!);

        try
        {
            Assert.False(scene.Open());

            scene.AssertUnspent();
        }
        finally
        {
            TcgSet.cache.Remove(setId);
        }
    }

    private static bool Veto() => false;

    private static bool HandRotation(ref Quaternion __result)
    {
        __result = Quaternion.identity;
        return false;
    }

    private static bool ReturnNull(ref Carryable? __result)
    {
        __result = null;
        return false;
    }

    private static void AfterPlacement(ref Carryable __result)
    {
        StockScene scene = s_scene!;
        if (string.Equals(scene.Fault, "advanced", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("after advance");
        }

        switch (scene.Fault)
        {
            case "substitute":
                __result = scene.Next;
                break;
            case "cards":
                scene.Opening.Collection.owned.Clear();
                break;
            case "hands":
                scene.Opening.Shop.hands = null;
                break;
            case "format":
                scene.ChangeFormat();
                break;
        }
    }

    private static IEnumerable<CodeInstruction> ShimPlacement(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo place = AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.PlaceAt));
        MethodInfo advance = AccessTools.DeclaredMethod(
            typeof(PlayerHands),
            nameof(PlayerHands.NextFromStack)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(place))
            {
                instruction.ReplaceWithCall(PlaceAt);
            }
            else if (instruction.Calls(advance))
            {
                instruction.ReplaceWithCall(Advance);
            }

            yield return instruction;
        }
    }

    private static void Advance(PlayerHands hands)
    {
        hands.Held = hands.Stack[0];
        hands.Stack.RemoveAt(0);
    }

    private static void PlaceAt(
        Carryable carry,
        Vector3 position,
        Quaternion rotation,
        Transform? parent
    )
    {
        StockScene scene = s_scene!;
        carry.IsHeld = false;
        scene.Geometry = new OpeningGameCalls.HeldGeometry(
            parent,
            position,
            rotation,
            position,
            rotation
        );
        if (string.Equals(scene.Fault, "partial", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("partial placement");
        }

        carry.shelved = true;
    }

    private sealed class StockScene : OpeningGameCalls, IDisposable
    {
        private readonly TcgLibrary? _previousLibrary = TcgLibrary.cached;
        private readonly ExactPatchScope _foreign = new("tests.tcg.held-placement");
        private readonly ManagedPatchCompilation _placement;
        private readonly Product _product = FakeUnityObject.CreateLive<Product>();
        private readonly Carryable _held = FakeUnityObject.CreateLive<Carryable>();
        private readonly PlayerHands _hands;
        private readonly HeldGeometry _prior = new(
            FakeUnityObject.CreateLive<Transform>(),
            Vector3.one,
            Quaternion.identity,
            Vector3.one,
            Quaternion.identity
        );

        internal Carryable Next { get; } = FakeUnityObject.CreateLive<Carryable>();
        internal OpeningDispatchFixture Opening { get; }
        internal string Fault { get; }
        internal HeldGeometry Geometry { get; set; }
        internal int Consumed { get; private set; }

        internal StockScene(string fault)
        {
            s_scene = this;
            Fault = fault;
            Geometry = _prior;
            _foreign.Patch(
                AccessTools.DeclaredMethod(
                    typeof(Quaternion),
                    nameof(Quaternion.Euler),
                    [typeof(float), typeof(float), typeof(float)]
                ),
                prefix: new HarmonyMethod(typeof(HeldOpeningDispatchTests), nameof(HandRotation))
            );
            _hands = FakeUnityObject.CreateLive<PlayerHands>();
            Opening = new OpeningDispatchFixture();
            _hands.Held = _held;
            _held.IsHeld = Next.IsHeld = true;
            FakeUnityObject.SetField(
                _hands,
                nameof(PlayerHands.Stack),
                new List<Carryable> { Next }
            );
            Opening.Shop.hands = _hands;
            Opening.Stock = this;
            Opening.EnableOpening();
            Opening.InstallHeldSeams();
            ConfigureArt();
            _placement = new ManagedPatchCompilation(Placement);
            InstallPlacement();
        }

        private void ConfigureArt()
        {
            var library = FakeUnityObject.CreateLive<TcgLibrary>();
            library.sets = [];
            library.packFront = FakeUnityObject.CreateLive<Texture2D>();
            library.packSkin = FakeUnityObject.CreateLive<Texture2D>();
            library.packPrefab = FakeUnityObject.CreateLive<GameObject>();
            TcgLibrary.cached = library;
            ProductData data = TcgGame.Data(TcgCatalogue.PackId(Opening.Set));
            data.cover = library.packFront;
            data.skin = library.packSkin;
            data.prefab = library.packPrefab;
            data.packaging = GoodsPack.PillowHolo;
            _product.data = data;
        }

        private void InstallPlacement()
        {
            HarmonyMethod? prefix = Fault switch
            {
                "veto" => new HarmonyMethod(typeof(HeldOpeningDispatchTests), nameof(Veto)),
                "null" => new HarmonyMethod(typeof(HeldOpeningDispatchTests), nameof(ReturnNull)),
                _ => null,
            };
            _foreign.Patch(
                Placement,
                prefix: prefix,
                transpiler: new HarmonyMethod(
                    typeof(HeldOpeningDispatchTests),
                    nameof(ShimPlacement)
                ),
                postfix: new HarmonyMethod(typeof(HeldOpeningDispatchTests), nameof(AfterPlacement))
            );
        }

        internal bool Open() => Opening.OpenHeld();

        internal void SetHeldPackId(string id)
        {
            ProductData data = FakeUnityObject.CreateLive<ProductData>();
            data.id = id;
            data.format = ProductFormat.TcgPack;
            _product.data = data;
        }

        internal void ChangeFormat() => _product.data.format = ProductFormat.FigureLoose;

        internal void AssertQuarantined()
        {
            Assert.Same(Next, _hands.Held);
            _product.data.format = ProductFormat.TcgPack;
            _hands.Held = _held;
            _held.IsHeld = true;
            Opening.Shop.hands = _hands;

            Assert.False(Open());
            Assert.Equal(0, Consumed);
        }

        internal void VetoBuild() =>
            _foreign.Patch(
                OpeningDispatchFixture.Build,
                prefix: new HarmonyMethod(typeof(HeldOpeningDispatchTests), nameof(Veto))
                {
                    priority = Priority.First,
                }
            );

        internal void AssertUnspent()
        {
            Assert.Same(_held, _hands.Held);
            Assert.True(_held.IsHeld);
            Assert.Same(Next, Assert.Single(_hands.Stack));
            Assert.Equal(_prior, Geometry);
            Assert.Equal(0, Consumed);
            Assert.Empty(Opening.Collection.owned);
            Assert.Equal(0, Opening.Collection.packsOpened);
            Assert.Equal(0, Opening.WaitCalls);
            Assert.False(Opening.Shop.Modal);
        }

        internal void AssertCommitted()
        {
            Assert.Same(Next, _hands.Held);
            Assert.Empty(_hands.Stack);
            Assert.False(_held.IsHeld);
            Assert.Equal(1, Consumed);
            Assert.Equal(2, Opening.Collection.owned.Count);
            Assert.Equal(1, Opening.Collection.packsOpened);
        }

        internal override Product? HeldProduct(PlayerHands hands) => ProductOf(hands.Held);

        internal override Product? ProductOf(Carryable carryable) =>
            ReferenceEquals(carryable, _held) ? _product : null;

        internal override HeldGeometry ReadGeometry(Carryable carryable) => Geometry;

        internal override void RestoreGeometry(Carryable carryable, HeldGeometry geometry) =>
            Geometry = geometry;

        internal override void GrabPack(Carryable carryable, Transform? parent) =>
            carryable.IsHeld = true;

        internal override Carryable? PlacePack(PlayerHands hands) =>
            _placement.GetWrapper<Func<PlayerHands, Vector3, Quaternion, Transform?, Carryable?>>()(
                hands,
                Vector3.zero,
                Quaternion.identity,
                null
            );

        internal override void Consume(Carryable carryable, ShopGame game, string id, string title)
        {
            Assert.Same(_held, carryable);
            Consumed++;
        }

        public void Dispose()
        {
            _placement.Dispose();
            Opening.Dispose();
            _foreign.Dispose();
            TcgLibrary.cached = _previousLibrary;
            s_scene = null;
        }
    }
}
