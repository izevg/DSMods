using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StaffBurstDispatchTests
{
    private const string Owner = "com.dojinshishop.zeroday.protonperf";
    private const string Foreign = "tests.staff-burst.foreign";

    [Fact]
    public void ShippingForgetStopsTheStaffWindowAndRemovesOnlyThePickedUpCopy()
    {
        using var directory = new TemporaryDirectory();
        using var scene = new CounterRuntimeHarness { Frame = 60 };
        using var state = new TeardownScope();
        PrepareSettings(directory, state);

        MethodInfo target = AccessTools.DeclaredMethod(
            typeof(StockBatcher.Batch),
            nameof(StockBatcher.Batch.Forget)
        );
        using var compilation = new ManagedPatchCompilation(target);
        using var foreign = new ExactPatchScope(Foreign);
        foreign.Patch(target, postfix: Hook(nameof(KeepForeignOwner)));
        using PatchLease? local = IntersectionJourney.InstallLocal(
            new ProtonPerfModule(),
            target,
            AccessTools.DeclaredMethod(typeof(StaffAgent), nameof(StaffAgent.PutOne))
        );
        Assert.NotNull(local);

        var (batch, staff, departing, retained) = CreateSlot(state, scene);
        var shouldWait = CounterRuntimeHarness.GetCompiled<Func<StockBatcher.Batch, bool>>(
            typeof(StockRebuildPatch),
            "ShouldWaitWithOriginals",
            [typeof(StockBatcher.Batch)]
        );
        StockRebuildPatch.RecordStaffPlacement(staff, batch.slot, now: 1d);
        scene.Frame += 66;
        Assert.True(shouldWait(batch));

        compilation.GetWrapper<Action<StockBatcher.Batch, Product>>()(batch, departing);

        Assert.Same(retained, Assert.Single(batch.byProduct).Key);
        Assert.False(shouldWait(batch));
        Assert.False(batch.merged);
        Assert.Contains(Owner, Harmony.GetPatchInfo(target).Owners);
        local.Dispose();
        Assert.Equal(new[] { Foreign }, Harmony.GetPatchInfo(target).Owners);
    }

    [Fact]
    public void OnlyAnExecutedSettleEndsTheStaffBurst()
    {
        using var directory = new TemporaryDirectory();
        using var scene = new CounterRuntimeHarness { Frame = 60 };
        using var state = new TeardownScope();
        PrepareSettings(directory, state);
        var (batch, staff, _, _) = CreateSlot(state, scene);
        var wait = CounterRuntimeHarness.GetCompiled<Func<StockBatcher.Batch, bool>>(
            typeof(StockRebuildPatch),
            "ShouldWaitWithOriginals",
            [typeof(StockBatcher.Batch)]
        );
        StockRebuildPatch.RecordStaffPlacement(staff, batch.slot, now: 1d);

        StockRebuildPatch.BatchSettled(batch, false);
        Assert.True(wait(batch));
        StockRebuildPatch.BatchSettled(batch, true);

        Assert.False(wait(batch));
        Assert.Equal(2, batch.members.Count);
    }

    private static void PrepareSettings(TemporaryDirectory directory, TeardownScope state)
    {
        var config = new ConfigFile(Path.Combine(directory.Path, "burst.cfg"), false);
        ConfigEntry<float>? quiet = StockRebuildPatch.QuietSeconds;
        bool slicing = StockBatcher.SwSlice.On;
        state.Register(() =>
        {
            StockRebuildPatch.QuietSeconds = quiet;
            StockBatcher.SwSlice.On = slicing;
        });
        StockRebuildPatch.QuietSeconds = config.Bind("ProtonPerf", "ShelfQuietSeconds", 0.30f);
        StockBatcher.SwSlice.On = true;
    }

    private static (StockBatcher.Batch, StaffAgent, Product, Product) CreateSlot(
        TeardownScope state,
        CounterRuntimeHarness scene
    )
    {
        ShelfSlot slot = FakeUnityObject.CreateLive<ShelfSlot>();
        var batch = new StockBatcher.Batch
        {
            slot = slot,
            stale = true,
            built = true,
        };
        StockBatcher.batches.Add(slot, batch);
        state.Register(() =>
        {
            StockBatcher.batches.Remove(slot);
            StockRebuildPatch.BatchSettled(batch, true);
        });

        Product departing = AddMember(batch);
        Product retained = AddMember(batch);
        StaffAgent staff = scene.AddComponent<StaffAgent>(scene.CreateGameObject().Go);
        staff.slot = slot;
        staff.rs = StaffAgent.RState.Placing;
        return (batch, staff, departing, retained);
    }

    private static Product AddMember(StockBatcher.Batch batch)
    {
        Product product = FakeUnityObject.CreateLive<Product>();
        var member = new StockBatcher.Member { p = product };
        batch.members.Add(member);
        batch.byProduct.Add(product, member);
        return product;
    }

    private static HarmonyMethod Hook(string name) => new(typeof(StaffBurstDispatchTests), name);

    private static void KeepForeignOwner() { }
}
