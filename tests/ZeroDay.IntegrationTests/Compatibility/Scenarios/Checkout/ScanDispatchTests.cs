using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ScanDispatchTests
{
    private static readonly MethodInfo Target = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.ScanOne)
    );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InstalledCheckoutOwnersReconcileTheExactZeroPriceLineEvenIfAProviderChangesTheResult(
        bool layoutFirst
    )
    {
        using var journey = new CheckoutScan(layoutFirst);
        journey.ChangeResult();

        int returned = journey.Scan();

        Assert.Equal(-42, returned);
        journey.AssertOneZeroPriceScan();
        Assert.True(journey.NativeBaggingRan);
    }

    [Fact]
    public void ReentrantReplacementMotionSurvivesNativeStopAndBaggingGo()
    {
        using var journey = new CheckoutScan(layoutFirst: true);
        journey.ReplaceMotionOnChanged();

        int returned = journey.Scan();

        Assert.Equal(0, returned);
        journey.AssertOneZeroPriceScan();
        Assert.Equal(CheckoutScan.ForeignDestination, journey.NativeMotion.to);
        Assert.False(journey.NativeBaggingRan);
        Assert.False(CounterRuntimeHarness.HasRegisterState(journey.Register));
    }

    [Fact]
    public void ThrowFromTheChangedObserverStillReconcilesTheCommittedLine()
    {
        using var journey = new CheckoutScan(layoutFirst: false);
        journey.ThrowOnChanged();

        var failure = Assert.Throws<InvalidOperationException>(() => journey.Scan());

        Assert.Equal("scan Changed observer", failure.Message);
        journey.AssertOneZeroPriceScan();
        Assert.False(journey.NativeBaggingRan);
    }

    [Fact]
    public void VetoWithPlausibleZeroResultDoesNotPublishAnUnscannedRow()
    {
        using var journey = new CheckoutScan(layoutFirst: true);
        var before = journey.VisiblePose;
        journey.Veto();

        int returned = journey.Scan();

        Assert.Equal(0, returned);
        Assert.All(journey.Register.Session.Lines, line => Assert.False(line.scanned));
        Assert.False(journey.NativeBaggingRan);
        Assert.True(journey.MotionEnabled);
        Assert.Equal(before, journey.VisiblePose);
    }

    [Fact]
    public void ScanningReleasesTheQueuedDropAtItsDisplayedPose()
    {
        using var journey = new CheckoutScan(layoutFirst: true);
        var displayed = journey.VisiblePose;

        journey.Scan();

        journey.AssertOneZeroPriceScan();
        Assert.Equal(displayed, journey.VisiblePose);
        Assert.True(journey.NativeBaggingRan);
    }

    [Fact]
    public void ScanningTheSameLineAgainLeavesItsFlightAlone()
    {
        using var journey = new CheckoutScan(layoutFirst: true);
        journey.Scan();
        CounterMove move = journey.NativeMotion;
        Vector3 destination = move.to;
        var pose = journey.VisiblePose;

        journey.Scan();

        journey.AssertOneZeroPriceScan();
        Assert.Same(move, journey.NativeMotion);
        Assert.Equal(destination, move.to);
        Assert.Equal(pose, journey.VisiblePose);
    }

    [Fact]
    public void RolledScanWithoutLayoutCommitsTheNativeBagAdvance()
    {
        using var journey = new CheckoutScan(layoutFirst: false, layout: false);
        journey.StageRoll();

        int returned = journey.Scan();

        Assert.Equal(0, returned);
        journey.AssertOneZeroPriceScan();
        Assert.Equal(0.045f, journey.Register.baggedHeight, precision: 4);
        Assert.True(journey.NativeBaggingRan);
    }

    [Fact]
    public void SuppressedRolledBagMotionRestoresOnlyTheOwnedHeightAdvance()
    {
        using var journey = new CheckoutScan(layoutFirst: true);
        journey.StageRoll();
        journey.ReplaceMotionOnChanged();
        journey.Register.baggedHeight = 0.15f;

        int returned = journey.Scan();

        Assert.Equal(0, returned);
        journey.AssertOneZeroPriceScan();
        Assert.Equal(0.15f, journey.Register.baggedHeight, precision: 4);
        Assert.Equal(CheckoutScan.ForeignDestination, journey.NativeMotion.to);
    }

    [Fact]
    public void ShippingScanOfTheBaseDropsTheRemainingBooksAtTheirExistingCoordinates()
    {
        using var journey = new CheckoutScan(
            layoutFirst: true,
            format: ProductFormat.Doujin,
            count: 4
        );
        journey.SettleInitialDisplay();
        var middle = journey.Register.items[1];
        var top = journey.Register.items[3];
        Vector3 middleBefore = middle.restPos;
        Vector3 topBefore = top.restPos;
        Assert.True(topBefore.y > middleBefore.y);

        journey.Scan();

        Assert.Equal((middleBefore.x, middleBefore.z), (middle.restPos.x, middle.restPos.z));
        Assert.Equal((topBefore.x, topBefore.z), (top.restPos.x, top.restPos.z));
        Assert.True(middle.restPos.y < middleBefore.y);
        Assert.True(top.restPos.y < topBefore.y);
        journey.AssertOneZeroPriceScan();
    }

    private static bool s_stagedRoll;

    private static bool HasStagedRoll(ref bool __result)
    {
        __result = s_stagedRoll;
        return false;
    }

    private static void ForeignResult(ref int __result) => __result = -42;

    private static bool ForeignVeto(ref int __result)
    {
        __result = 0;
        return false;
    }

    private static bool Stop(GameObject gameObject, Register register, CounterItem item)
    {
        CounterRuntimeHarness.GetCompiled<Action<GameObject, Register, CounterItem>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.StopAtScan),
            [typeof(GameObject), typeof(Register), typeof(CounterItem)]
        )(gameObject, register, item);
        return false;
    }

    private static bool StopNative(GameObject go)
    {
        CounterRuntimeHarness.InvokeCounterMoveStop(go);
        return false;
    }

    private static bool Reconcile(Register register, CounterItem item)
    {
        CounterRuntimeHarness.InvokeScan(register, item);
        return false;
    }

    private static bool Clear(Register register)
    {
        CounterRuntimeHarness.GetCompiled<Action<Register>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.Clear),
            [typeof(Register)]
        )(register);
        return false;
    }

    private sealed class CheckoutScan : IDisposable
    {
        internal static readonly Vector3 ForeignDestination = new(1.5f, 0.2f, 0.2f);
        private readonly CounterRuntimeHarness _scene = new() { TrackMoveGenerations = true };
        private readonly ExactPatchScope _adapters = new("tests.scan.transform-seams");
        private readonly ExactPatchScope _native = new("tests.scan.native");
        private readonly ExactPatchScope _foreign = new("tests.scan.foreign");
        private readonly ManagedPatchCompilation _compiled;
        private readonly PatchLease? _layout;
        private readonly PatchLease? _roll;
        private readonly GameObject _target;

        internal Register Register { get; } =
            (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        internal CounterMove NativeMotion => _scene.GetComponent<CounterMove>(_target)!;
        internal (Vector3 Position, Quaternion Rotation) VisiblePose => _scene.PoseOf(_target);
        internal bool MotionEnabled => _scene.IsEnabled(NativeMotion);
        internal bool NativeBaggingRan =>
            Register.baggedHeight > 0f && _scene.MoveGoCalls.Exists(move => move.Duration == 0.32f);

        internal CheckoutScan(
            bool layoutFirst,
            bool layout = true,
            ProductFormat format = ProductFormat.FigureLoose,
            int count = 2
        )
        {
            var session = new CheckoutSession();
            var items = new List<CounterItem>();
            (_target, _) = _scene.CreateGameObject();
            items.Add(AddProduct(_target, session, format));
            for (int i = 1; i < count; i++)
            {
                items.Add(AddProduct(_scene.CreateGameObject().Go, session, format));
            }
            FakeUnityObject.SetField(Register, nameof(Register.items), items);
            FakeUnityObject.SetField(Register, "<Session>k__BackingField", session);
            if (layout)
            {
                CounterRuntimeHarness.InvokeBegin(Register);
                Assert.True(CounterRuntimeHarness.HasRegisterState(Register));
            }
            InstallAdapterSeams();
            _compiled = new ManagedPatchCompilation(Target);
            if (layoutFirst)
            {
                _layout = layout
                    ? IntersectionJourney.InstallLocal(new CounterGoodsLayoutModule(), Target)
                    : null;
                _roll = IntersectionJourney.InstallLocal(new CounterTapestryModule(), Target);
            }
            else
            {
                _roll = IntersectionJourney.InstallLocal(new CounterTapestryModule(), Target);
                _layout = layout
                    ? IntersectionJourney.InstallLocal(new CounterGoodsLayoutModule(), Target)
                    : null;
            }

            _native.Patch(
                Target,
                transpiler: new HarmonyMethod(
                    typeof(CounterRuntimeHarness),
                    nameof(CounterRuntimeHarness.ReplaceUnityCalls)
                )
                {
                    priority = Priority.Last,
                }
            );
        }

        internal void SettleInitialDisplay() =>
            CounterIntegrationFixtures.AdvanceFrames(_scene, 120);

        private CounterItem AddProduct(GameObject go, CheckoutSession session, ProductFormat format)
        {
            Product product = _scene.AddComponent<Product>(go);
            product.format = format;
            var item = _scene.AddComponent<CounterItem>(go);
            item.register = Register;
            item.product = product;
            item.line = session.Lines.Count;
            session.Add("repeated-product", "Repeated product", 0, 0, 0);
            _scene.AddRenderer(
                go,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(
                    Vector3.zero,
                    format == ProductFormat.Doujin
                        ? CounterIntegrationFixtures.CheckoutSize(format)
                        : new Vector3(0.1f, 0.13f, 0.1f)
                ),
                true,
                true
            );
            return item;
        }

        private void InstallAdapterSeams()
        {
            s_stagedRoll = false;
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterTapestryVisual),
                    nameof(CounterTapestryVisual.IsStaged)
                ),
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(HasStagedRoll))
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Stop)),
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(StopNative))
            );
            var seam = new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterMoveAdapter),
                    nameof(CounterMoveAdapter.CaptureMove)
                ),
                transpiler: seam
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(CounterMoveAdapter),
                    nameof(CounterMoveAdapter.CaptureMotion)
                ),
                transpiler: seam
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(
                    typeof(TapestryCheckout),
                    nameof(TapestryCheckout.ConfirmBagMotion)
                ),
                transpiler: seam
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(CounterGoodsLayoutModule), "GoAtScan"),
                transpiler: seam
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.StopAtScan)),
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(Stop))
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.Scan)),
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(Reconcile))
            );
            _adapters.Patch(
                AccessTools.DeclaredMethod(typeof(RegisterGoods), nameof(RegisterGoods.Clear)),
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(Clear))
            );
        }

        internal int Scan() =>
            _compiled.GetWrapper<Func<Register, CounterItem, bool, int>>()(
                Register,
                Register.items[0],
                false
            );

        internal void StageRoll()
        {
            Register.items[0].product.format = ProductFormat.Tapestry;
            s_stagedRoll = true;
        }

        internal void ChangeResult() =>
            _foreign.Patch(
                Target,
                postfix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(ForeignResult))
            );

        internal void Veto() =>
            _foreign.Patch(
                Target,
                prefix: new HarmonyMethod(typeof(ScanDispatchTests), nameof(ForeignVeto))
                {
                    priority = Priority.First,
                }
            );

        internal void ThrowOnChanged() =>
            Register.Session.Changed += static _ =>
                throw new InvalidOperationException("scan Changed observer");

        internal void ReplaceMotionOnChanged() =>
            Register.Session.Changed += _ =>
                CounterRuntimeHarness.StubCounterMoveGo(
                    _target,
                    ForeignDestination,
                    Quaternion.identity,
                    0.2f,
                    0f,
                    0f
                );

        internal void AssertOneZeroPriceScan()
        {
            Assert.True(Register.Session.Lines[0].scanned);
            Assert.False(Register.Session.Lines[1].scanned);
            Assert.Equal(0, Register.Session.Total);
        }

        public void Dispose()
        {
            _foreign.Dispose();
            _native.Dispose();
            _roll?.Dispose();
            _layout?.Dispose();
            _compiled.Dispose();
            _adapters.Dispose();
            _scene.Dispose();
        }
    }
}
