using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TapestryCheckoutDispatchTests
{
    private static readonly MethodInfo Target = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.Begin)
    );
    private static readonly MethodInfo ScanTarget = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.ScanOne)
    );
    private static readonly List<Product> Released = [];
    private static bool s_throw;
    private static bool s_throwOnRelease;

    [Fact]
    public void OnlyStagedRollsAdvanceTheirOwnColumn()
    {
        var columns = new CheckoutRollColumns();
        Assert.Equal(0.01f, columns.Stage(0, 0.01f, staged: false).Thickness);
        Assert.Equal(0f, columns.Offset(0));

        CheckoutRollAdvance rolled = columns.Stage(0, 0.01f, staged: true);

        Assert.Equal(0.044f, rolled.Thickness);
        Assert.Equal(rolled.ExtraHeight, columns.Offset(0));
        Assert.Equal(0f, columns.Offset(1));
    }

    [Fact]
    public void FailedBagAdvanceRollsBackOnlyItsOwnUncommittedHeight()
    {
        var move = new CheckoutBagAdvance(0.10f, 0.145f);

        Assert.Equal(0.10f, move.Rollback(0.145f, ownsCheckout: true, launched: false));
        Assert.Null(move.Rollback(0.145f, ownsCheckout: true, launched: true));
        Assert.Null(move.Rollback(0.145f, ownsCheckout: false, launched: false));
        Assert.Null(move.Rollback(0.16f, ownsCheckout: true, launched: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedBeginRestoresTheFlatColumnAndPendingDropWithLayoutEnabledOrDisabled(
        bool layout
    )
    {
        using var journey = new CheckoutJourney(layout, fail: true);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            journey.Begin()
        );

        Assert.Equal("draw goods fault", error.Message);
        CounterItem[] items = journey.Register.items.ToArray();
        Assert.Equal(2, items.Length);
        float nativeHeight = ProductFormats.Size(ProductFormat.Tapestry).z + 0.001f;
        Assert.Equal(nativeHeight, items[1].restPos.y - items[0].restPos.y, precision: 4);
        Assert.Equal(items[1].restPos, journey.MotionOf(1).to);
        Assert.Equal(2, Released.Count);
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedBeginRestoresTheFlatColumnWhenTheSecondGoReturnsNull(bool layout)
    {
        using var journey = new CheckoutJourney(layout, fail: true);
        journey.VetoSecondDrop();

        Assert.Throws<InvalidOperationException>(() => journey.Begin());

        float flat = ProductFormats.Size(ProductFormat.Tapestry).z + 0.001f;
        Assert.Equal(
            flat,
            journey.Register.items[1].restPos.y - journey.Register.items[0].restPos.y,
            4
        );
        Assert.Equal(flat, journey.PoseOf(1).y - journey.PoseOf(0).y, 4);
        Assert.Null(journey.MotionOf(1));
        Assert.Equal(2, Released.Count);
    }

    [Fact]
    public void SuccessfulBeginUsesTheRolledAdvanceForOnlyItsOwnColumn()
    {
        using var journey = new CheckoutJourney(layout: false, fail: false);

        bool result = journey.Begin();

        Assert.True(result);
        Assert.Equal(
            0.045f,
            journey.Register.items[1].restPos.y - journey.Register.items[0].restPos.y,
            precision: 4
        );
        Assert.Empty(Released);
    }

    [Fact]
    public void ShippingScanKeepsTheRolledAdvanceAfterRotationWithLayoutSuspended()
    {
        using var visual = new TapestryVisualFixture(withLod: false, childCollider: false);
        using var journey = new CheckoutJourney(layout: true, fail: false, visual: visual);
        using var layoutSuspension = CounterGoodsLayoutModule.Suspend();
        using var visualLifetime = new TeardownScope();
        CounterTapestryVisual.Activate(visualLifetime);

        Assert.True(journey.Begin());
        Assert.True(visual.HasRoll);
        Assert.Equal(
            0.045f,
            journey.Register.items[1].restPos.y - journey.Register.items[0].restPos.y,
            precision: 4
        );
        GameObject product = UnitySceneFixture.StubComponentGetGameObject(visual.Product);
        CounterMove.Stop(product);
        var rotation = new Quaternion(0.70710677f, 0f, 0f, 0.70710677f);
        visual.Scene.SetPose(product, visual.Scene.PoseOf(product).Position, rotation);
        // Unity recomputes lossyScale from the rotated world matrix.
        visual.ProductLossyScale = new Vector3(float.BitIncrement(1f), 1f, 1f);
        float before = journey.Register.baggedHeight;

        Assert.Equal(0, journey.Scan());

        Assert.True(journey.Register.Session.Lines[0].scanned);
        Assert.Equal(0.045f, journey.Register.baggedHeight - before, precision: 4);
        Assert.True(visual.HasRoll);
        Assert.Equal(0.32f, journey.MotionOf(0).dur);
    }

    [Fact]
    public void FailedBeginReleasesBothRollsWhenOneReleaseThrows()
    {
        using var journey = new CheckoutJourney(layout: false, fail: true, failRelease: true);

        var fault = Assert.Throws<InvalidOperationException>(() => journey.Begin());

        Assert.Equal("draw goods fault", fault.Message);
        Assert.Equal(2, Released.Count);
        var cleanup = Assert.IsType<AggregateException>(fault.Data[nameof(TapestryCheckout)]);
        Assert.Equal("release first roll", Assert.Single(cleanup.InnerExceptions).Message);
    }

    private static bool FakeVisual(Product product, ref bool __result)
    {
        __result = product.Format == ProductFormat.Tapestry;
        return false;
    }

    private static bool Reclaim(Product product)
    {
        Released.Add(product);
        if (s_throwOnRelease && Released.Count == 1)
        {
            throw new InvalidOperationException("release first roll");
        }

        return false;
    }

    private static string CustomerLine(
        CustomerAgent _,
        string __,
        string ___,
        int ____,
        string _____
    ) => "checkout";

    private static void Silence(ShopGame _, CustomerAgent __, string ___, float ____) { }

    private static void Beep(ShopGame _, Register __) { }

    private static Quaternion Lying(Register _) => Quaternion.identity;

    private static int MarketPrice(GameState _, string __) => 0;

    private static string ProductName(UnityEngine.Object _) => "same-tapestry";

    private static Vector3 OnCounter(Register _, float x, float y, float z) => new(x, y + 0.9f, z);

    private static CatalogueItem CatalogueEntry(GameState _, string id) => new() { id = id };

    private static string Title(CatalogueItem _) => "Tapestry";

    private static void Tame(CounterItem _) { }

    private static void DrawGoods(Register _, string __)
    {
        if (s_throw)
        {
            throw new InvalidOperationException("draw goods fault");
        }
    }

    private static IEnumerable<CodeInstruction> ShimName(IEnumerable<CodeInstruction> incoming)
    {
        var name = AccessTools.DeclaredPropertyGetter(
            typeof(UnityEngine.Object),
            nameof(UnityEngine.Object.name)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(name))
                instruction.ReplaceWithCall(ProductName);
            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ShimBegin(IEnumerable<CodeInstruction> incoming)
    {
        var draw = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.DrawGoods));
        var lying = AccessTools.DeclaredPropertyGetter(typeof(Register), nameof(Register.Lying));
        var tame = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.TameOnCounter));
        var market = AccessTools.DeclaredMethod(typeof(GameState), nameof(GameState.MarketPrice));
        var price = AccessTools.DeclaredMethod(typeof(GameState), nameof(GameState.Price));
        var catalogue = AccessTools.DeclaredMethod(typeof(GameState), nameof(GameState.Item));
        var title = AccessTools.DeclaredPropertyGetter(
            typeof(CatalogueItem),
            nameof(CatalogueItem.Title)
        );
        var onCounter = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.OnCounter));
        var say = AccessTools.DeclaredMethod(
            typeof(ShopGame),
            nameof(ShopGame.Say),
            [typeof(CustomerAgent), typeof(string), typeof(float)]
        );
        var line = AccessTools.DeclaredMethod(
            typeof(CustomerAgent),
            nameof(CustomerAgent.Line),
            [typeof(string), typeof(string), typeof(int), typeof(string)]
        );
        foreach (
            CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(
                ShimName(incoming)
            )
        )
        {
            if (instruction.Calls(draw))
                instruction.ReplaceWithCall(DrawGoods);
            else if (instruction.Calls(lying))
                instruction.ReplaceWithCall(Lying);
            else if (instruction.Calls(tame))
                instruction.ReplaceWithCall(Tame);
            else if (instruction.Calls(market) || instruction.Calls(price))
                instruction.ReplaceWithCall(MarketPrice);
            else if (instruction.Calls(catalogue))
                instruction.ReplaceWithCall(CatalogueEntry);
            else if (instruction.Calls(title))
                instruction.ReplaceWithCall(Title);
            else if (instruction.Calls(onCounter))
                instruction.ReplaceWithCall(OnCounter);
            else if (instruction.Calls(say))
                instruction.ReplaceWithCall(Silence);
            else if (instruction.Calls(line))
                instruction.ReplaceWithCall(CustomerLine);

            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ShimScan(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo beep = AccessTools.DeclaredMethod(
            typeof(ShopGame),
            nameof(ShopGame.Beep),
            [typeof(Register)]
        );
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.Calls(beep))
                instruction.ReplaceWithCall(Beep);
            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ShimBagMotion(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo go = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go));
        foreach (CodeInstruction instruction in incoming)
        {
            yield return instruction.Calls(go)
                ? instruction
                : CounterRuntimeHarness.ReplaceUnityCalls([instruction]).Single();
        }
    }

    private sealed class CheckoutJourney : IDisposable
    {
        private readonly CounterRuntimeHarness _scene;
        private readonly TapestryVisualFixture? _visual;
        private readonly ExactPatchScope _unity = new("tests.roll.unity");
        private readonly ExactPatchScope _native = new("tests.roll.register-native");
        private readonly ManagedPatchCompilation _compiled;
        private readonly ManagedPatchCompilation? _scanCompiled;
        private readonly PatchLease? _roll;
        private readonly PatchLease? _layout;
        private readonly List<Product> _products = [];
        private readonly List<GameObject> _objects = [];
        private readonly CustomerAgent _customer = FakeUnityObject.CreateLive<CustomerAgent>();

        internal Register Register { get; } =
            (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

        internal CheckoutJourney(
            bool layout,
            bool fail,
            bool failRelease = false,
            TapestryVisualFixture? visual = null
        )
        {
            _visual = visual;
            _scene = visual?.Scene ?? new CounterRuntimeHarness();
            s_throw = fail;
            s_throwOnRelease = failRelease;
            Type beginClosure = AccessTools.Inner(typeof(Register), "<>c__DisplayClass108_0");
            var names = new HarmonyMethod(typeof(TapestryCheckoutDispatchTests), nameof(ShimName));
            _unity.Patch(
                AccessTools.DeclaredMethod(beginClosure, "<Begin>b__0"),
                transpiler: names
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(beginClosure, "<Begin>b__2"),
                transpiler: names
            );
            ConfigureBasket();
            InstallVisualSeams();
            if (visual is not null)
            {
                InstallBagMotionSeams();
            }
            _compiled = new ManagedPatchCompilation(Target);
            MethodInfo[] targets = visual is null ? [Target] : [Target, ScanTarget];
            _scanCompiled = visual is null ? null : new ManagedPatchCompilation(ScanTarget);
            _layout = layout
                ? IntersectionJourney.InstallLocal(new CounterGoodsLayoutModule(), targets)
                : null;
            _roll = IntersectionJourney.InstallLocal(new CounterTapestryModule(), targets);
            _native.Patch(
                Target,
                transpiler: new HarmonyMethod(
                    typeof(TapestryCheckoutDispatchTests),
                    nameof(ShimBegin)
                )
                {
                    priority = Priority.Last,
                }
            );
            if (_scanCompiled is not null)
            {
                _native.Patch(
                    ScanTarget,
                    transpiler: new HarmonyMethod(
                        typeof(TapestryCheckoutDispatchTests),
                        nameof(ShimScan)
                    )
                    {
                        priority = Priority.Last,
                    }
                );
            }
        }

        private void ConfigureBasket()
        {
            var game = FakeUnityObject.CreateLive<ShopGame>();
            game.state = new GameState { catalogue = new Catalogue() };
            FakeUnityObject.SetField(Register, nameof(Register.game), game);
            Register.mat = FakeUnityObject.CreateLive<Station>();
            FakeUnityObject.SetField(Register, nameof(Register.items), new List<CounterItem>());
            FakeUnityObject.SetField(Register, nameof(Register.ChangeHistory), new List<int>());
            if (_visual is null)
            {
                for (int row = 0; row < 2; row++)
                {
                    _products.Add(_scene.AddComponent<Product>(_scene.CreateGameObject().Go));
                }
            }
            else
            {
                _products.Add(_visual.Product);
                _products.Add(_visual.AddTapestry(_visual.Product.frontUV));
            }

            foreach (Product product in _products)
            {
                product.data ??= FakeUnityObject.CreateLive<ProductData>();
                product.data.id = "same-tapestry";
                product.data.format = ProductFormat.Tapestry;
                _objects.Add(UnitySceneFixture.StubComponentGetGameObject(product));
            }
        }

        private void InstallVisualSeams()
        {
            Type checkout = typeof(TapestryCheckout);
            var seam = new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(checkout, nameof(TapestryCheckout.BeginDrop)),
                transpiler: seam
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(AccessTools.Inner(checkout, "Drop"), "Restore"),
                transpiler: seam
            );
            if (_visual is not null)
            {
                return;
            }
            _unity.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.TryApplyRolledVisual)
                ),
                prefix: new HarmonyMethod(typeof(TapestryCheckoutDispatchTests), nameof(FakeVisual))
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.RestoreUnrolledVisual)
                ),
                prefix: new HarmonyMethod(typeof(TapestryCheckoutDispatchTests), nameof(Reclaim))
            );
        }

        private void InstallBagMotionSeams()
        {
            var unity = new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go)),
                transpiler: unity
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Stop)),
                transpiler: unity
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(
                    typeof(TapestryCheckout),
                    nameof(TapestryCheckout.ConfirmBagMotion)
                ),
                transpiler: unity
            );
            _unity.Patch(
                AccessTools.DeclaredMethod(typeof(CounterGoodsLayoutModule), "GoAtScan"),
                transpiler: new HarmonyMethod(
                    typeof(TapestryCheckoutDispatchTests),
                    nameof(ShimBagMotion)
                )
            );
        }

        internal bool Begin() =>
            _compiled.GetWrapper<Func<Register, CustomerAgent, List<Product>, bool>>()(
                Register,
                _customer,
                _products
            );

        internal int Scan() =>
            _scanCompiled!.GetWrapper<Func<Register, CounterItem, bool, int>>()(
                Register,
                Register.items[0],
                true
            );

        internal CounterMove MotionOf(int row) => _scene.GetComponent<CounterMove>(_objects[row])!;

        internal void VetoSecondDrop() =>
            _scene.AllowMove = move => !ReferenceEquals(move.Target, _objects[1]);

        internal Vector3 PoseOf(int row) => _scene.PoseOf(_objects[row]).Position;

        public void Dispose()
        {
            _native.Dispose();
            _roll?.Dispose();
            _layout?.Dispose();
            _scanCompiled?.Dispose();
            _compiled.Dispose();
            _unity.Dispose();
            if (_visual is null)
            {
                _scene.Dispose();
            }
            Released.Clear();
        }
    }
}
