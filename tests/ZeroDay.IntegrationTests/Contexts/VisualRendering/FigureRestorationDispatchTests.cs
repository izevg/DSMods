using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Fixtures;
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
        using var cache = new TemporaryDirectory();
        using var workers = new FigureWorkers(cache.Path);
        FieldInfo workersField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_workers");
        MethodInfo inCheckout = AccessTools.DeclaredMethod(typeof(FigureRuntime), "InCheckout");
        MethodInfo clearFinalizer = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "Clear"
        );
        try
        {
            workersField.SetValue(null, workers);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
            var product = FakeUnityObject.CreateLive<Product>();

            FigureRuntime.Checkout(register, [product]);
            Assert.True((bool)inCheckout.Invoke(null, [product])!);

            Assert.Null(clearFinalizer.Invoke(null, [register, null]));
            Assert.False((bool)inCheckout.Invoke(null, [product])!);
        }
        finally
        {
            FigureRuntime.Reset();
        }
    }

    [Fact]
    public void RegisterBeginPrefixWithNullBasketDoesNotThrowWhenWorkersAreActive()
    {
        using var cache = new TemporaryDirectory();
        using var workers = new FigureWorkers(cache.Path);
        FieldInfo workersField = AccessTools.DeclaredField(typeof(FigureRuntime), "s_workers");
        MethodInfo checkoutStart = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "CheckoutStart"
        );
        try
        {
            workersField.SetValue(null, workers);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

            Exception? error = Record.Exception(() => checkoutStart.Invoke(null, [register, null]));
            Assert.Null(error);
        }
        finally
        {
            FigureRuntime.Reset();
        }
    }
}
