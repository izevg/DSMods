using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Game;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class FigureRestorationDispatchTests
{
    private sealed class DummyLodRuntime : IAsyncMeshLodRuntime
    {
        public bool HasActiveReadback => false;

        public PortResult<long> TrySubmit(MeshLodRequest request) => new(PortStatus.Busy, 0);

        public void Pump(int frame) { }

        public void Cancel(long ticket) { }

        public void Dispose() { }
    }

    [Fact]
    public void RequiredConsumersHaveFirstPriorityRestorationAndUnpatchCleanly()
    {
        const string owner = "tests.visual-rendering.restoration";
        var module = new VisualRenderingModule();
        PatchPlan plan = module.CreatePatchPlan();
        using var compilation = new ManagedPatchCompilation();
        var consumers = new[]
        {
            AccessTools.DeclaredMethod(typeof(InspectMode), "Lift"),
            AccessTools.DeclaredMethod(typeof(InspectMode), nameof(InspectMode.End)),
            AccessTools.DeclaredMethod(typeof(SlotPlacer), nameof(SlotPlacer.Detach)),
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Product)]
            ),
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Carryable)]
            ),
            AccessTools.DeclaredMethod(typeof(PlayerHands), nameof(PlayerHands.AddToStack)),
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.Pickup)),
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.HoldAt)),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin)),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Bag)),
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)]
            ),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.SetLook)),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.SetData)),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.Apply)),
            AccessTools.DeclaredMethod(typeof(Product), "OnDisable"),
            AccessTools.DeclaredMethod(typeof(ShelfItem), "OnDisable"),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Stock)),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Rebuild)),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Restore)),
        };
        using (PatchLease lease = PatchInstaller.Install(owner, plan, _ => { }))
        {
            Assert.True(lease.IsActive);
            Assert.Equal(43, lease.Snapshot.Count);
            Assert.Equal(
                25,
                lease.Snapshot.Select(static entry => entry.Original).Distinct().Count()
            );
            Assert.Equal(
                plan.Capture().Sum(static target => target.Methods.Count()),
                lease.Snapshot.Count
            );
            Assert.All(
                lease.Snapshot,
                entry => Assert.True(entry.Effective, entry.Original.ToString())
            );
            foreach (var consumer in consumers)
            {
                Assert.Contains(
                    Harmony.GetPatchInfo(consumer).Prefixes,
                    patch =>
                        string.Equals(patch.owner, owner, StringComparison.Ordinal)
                        && patch.priority == Priority.First
                );
            }
        }

        foreach (var consumer in consumers)
        {
            Assert.DoesNotContain(owner, Harmony.GetPatchInfo(consumer)?.Owners.ToArray() ?? []);
        }
    }

    [Fact]
    public void RegisterClearTwoBoolOverloadClearsCheckoutTracking()
    {
        using var runtime = new DummyLodRuntime();
        MethodInfo inCheckout = AccessTools.DeclaredMethod(typeof(FigureRuntime), "InCheckout");
        MethodInfo clearFinalizer = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "Clear"
        );
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
            var product = FakeUnityObject.CreateLive<Product>();

            FigureRuntime.Checkout(register, [product]);
            Assert.True((bool)inCheckout.Invoke(null, [product])!);

            Assert.Null(clearFinalizer.Invoke(null, [register, null]));
            Assert.False((bool)inCheckout.Invoke(null, [product])!);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }

    [Fact]
    public void RegisterBeginPrefixWithNullBasketDoesNotThrowWhenRuntimeIsActive()
    {
        using var runtime = new DummyLodRuntime();
        MethodInfo checkoutStart = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "CheckoutStart"
        );
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

            Exception? error = Record.Exception(() => checkoutStart.Invoke(null, [register, null]));
            Assert.Null(error);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }
}
