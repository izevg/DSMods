using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk.Dispatch;

public sealed class LeaseBrokerTests
{
    [Fact]
    public void ExclusiveLeaseRejectsConcurrentOwnerAndAllowsReacquireAfterReleaseOrInvalidate()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        broker.RegisterExclusive(SdkLeaseKeys.SharedMesh);

        using var scopeA = new TeardownScope();
        using var scopeB = new TeardownScope();
        ILeaseBroker viewA = broker.CreateScoped(scopeA, static () => true);
        ILeaseBroker viewB = broker.CreateScoped(scopeB, static () => true);
        var target = FakeUnityObject.CreateLive<MeshFilter>();
        Handle handle = slots.Identify(target, new NamespacedId("modsbase", "shared-mesh"));
        var ownerA = new NamespacedId("org.alpha", "writer");
        var ownerB = new NamespacedId("org.beta", "writer");

        PortResult<ILease?> first = viewA.For(SdkLeaseKeys.SharedMesh).TryAcquire(handle, ownerA);
        PortResult<ILease?> conflict = viewB
            .For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(handle, ownerB);

        Assert.True(first.IsReady);
        Assert.NotNull(first.Value);
        Assert.True(first.Value!.IsCurrent);
        Assert.Equal(PortStatus.Busy, conflict.Status);
        Assert.Null(conflict.Value);

        first.Value.Dispose();
        Assert.False(first.Value.IsCurrent);

        PortResult<ILease?> second = viewB.For(SdkLeaseKeys.SharedMesh).TryAcquire(handle, ownerB);
        Assert.True(second.IsReady);
        Assert.NotNull(second.Value);
        Assert.True(second.Value!.Generation > first.Value.Generation);

        slots.Invalidate(handle);
        Assert.False(second.Value.IsCurrent);
    }

    [Fact]
    public void ShadowSlotRestoresOnlyWhenCurrentDistanceMatchesWrittenCapAndRejectsNestedBegin()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        var target = FakeUnityObject.CreateLive<Camera>();
        Handle handle = slots.Identify(target, new NamespacedId("modsbase", "shadow-distance"));

        ShadowGrant grant = shadowSlot.Begin(handle, authored: 50f, cap: 24f);
        ShadowGrant nested = shadowSlot.Begin(handle, authored: 50f, cap: 18f);

        Assert.True(grant.Accepted);
        Assert.Equal(24f, grant.EffectiveDistance);
        Assert.False(nested.Accepted);

        ShadowRestore matching = shadowSlot.End(handle, grant.Generation, current: 24f);
        Assert.True(matching.ShouldRestore);
        Assert.Equal(50f, matching.AuthoredDistance);

        ShadowGrant second = shadowSlot.Begin(handle, authored: 50f, cap: 20f);
        ShadowRestore foreignWrite = shadowSlot.End(handle, second.Generation, current: 35f);
        Assert.False(foreignWrite.ShouldRestore);
    }

    [Fact]
    public void TenThousandLeaseAcquireDisposeCyclesRetainConstantCallbacksAndZeroActiveLeases()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        broker.RegisterExclusive(SdkLeaseKeys.SharedMesh);

        using var scope = new TeardownScope();
        ILeaseBroker view = broker.CreateScoped(scope, static () => true);
        var target = FakeUnityObject.CreateLive<MeshFilter>();
        Handle handle = slots.Identify(target, new NamespacedId("modsbase", "shared-mesh"));
        var owner = new NamespacedId("org.alpha", "churn");

        for (int i = 0; i < 10_000; i++)
        {
            PortResult<ILease?> acquired = view.For(SdkLeaseKeys.SharedMesh)
                .TryAcquire(handle, owner);
            Assert.True(acquired.IsReady);
            acquired.Value!.Dispose();
        }

        Assert.Equal(0, broker.ActiveLeaseCount);
        Assert.Equal(1, scope.PendingCount);
    }

    [Fact]
    public void DestroyedTargetAndInvalidatedHandleCannotReacquireAndSdkKernelRegistersShadowDistance()
    {
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(null, new Version(0, 1, 1), cache.Path);
        using ModContext ctx = kernel.CreateContext(
            "org.trusted",
            "m1",
            loadIndex: 0,
            trusted: true
        );
        Assert.True(ctx.Services.TryGet(out IResourceSlots? slots));
        Assert.True(ctx.Services.TryGet(out IShadowSlot? shadowSlot));

        var liveTarget = FakeUnityObject.CreateLive<MeshFilter>();
        Handle handle = slots!.Identify(liveTarget, new NamespacedId("modsbase", "shared-mesh"));

        // SdkKernel must register SdkLeaseKeys.ShadowDistance as an active channel.
        Handle shadowHandle = slots.Identify(
            liveTarget,
            new NamespacedId("modsbase", "shadow-distance")
        );
        PortResult<ILease?> shadowLease = ctx
            .Leases.For(SdkLeaseKeys.ShadowDistance)
            .TryAcquire(shadowHandle, 24f);
        Assert.True(shadowLease.IsReady);
        shadowLease.Value!.Dispose();

        // Invalidated handle must reject re-acquire with Stale until freshly identified.
        slots.Invalidate(handle);
        PortResult<ILease?> staleAfterInvalidate = ctx
            .Leases.For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(handle, new NamespacedId("org.trusted", "writer"));
        Assert.Equal(PortStatus.Stale, staleAfterInvalidate.Status);
        Assert.False(shadowSlot!.Begin(handle, authored: 50f, cap: 20f).Accepted);

        Handle refreshed = slots.Identify(liveTarget, new NamespacedId("modsbase", "shared-mesh"));
        Assert.NotEqual(handle, refreshed);
        PortResult<ILease?> reacquired = ctx
            .Leases.For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(refreshed, new NamespacedId("org.trusted", "writer"));
        Assert.True(reacquired.IsReady);
        reacquired.Value!.Dispose();

        // Destroyed Unity target must reject re-acquire with Stale and Identify must not mint live handle.
        FakeUnityObject.MarkDestroyed(liveTarget);
        PortResult<ILease?> staleAfterDestroy = ctx
            .Leases.For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(refreshed, new NamespacedId("org.trusted", "writer"));
        Assert.Equal(PortStatus.Stale, staleAfterDestroy.Status);
        Assert.False(shadowSlot.Begin(refreshed, authored: 50f, cap: 20f).Accepted);
        Assert.Equal(
            default,
            slots.Identify(liveTarget, new NamespacedId("modsbase", "shared-mesh"))
        );
    }

    [Fact]
    public void TenThousandDestroyedFiltersPruneReverseMetadataAfterDisposeAndGc()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        broker.RegisterExclusive(SdkLeaseKeys.SharedMesh);

        var property = new NamespacedId("modsbase", "shared-mesh");
        var owner = new NamespacedId("org.alpha", "churn");
        var scope = new TeardownScope();
        ILeaseBroker view = broker.CreateScoped(scope, static () => true);

        for (int i = 0; i < 10_000; i++)
        {
            var filter = FakeUnityObject.CreateLive<MeshFilter>();
            Handle handle = slots.Identify(filter, property);
            PortResult<ILease?> lease = view.For(SdkLeaseKeys.SharedMesh).TryAcquire(handle, owner);
            Assert.True(lease.IsReady);
            lease.Value!.Dispose();
            FakeUnityObject.MarkDestroyed(filter);
        }

        scope.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(0, broker.ActiveLeaseCount);
        Assert.Equal(0, slots.ReverseEntryCount);
    }

    [Fact]
    public void ShadowDistanceLeaseAndShadowSlotShareMinimumCapAndInvalidateOnTakeover()
    {
        using var cache = new TemporaryDirectory();
        using var kernel = new SdkKernel(null, new Version(0, 1, 1), cache.Path);
        using ModContext ctx = kernel.CreateContext(
            "org.trusted",
            "m1",
            loadIndex: 0,
            trusted: true
        );
        Assert.True(ctx.Services.TryGet(out IResourceSlots? slots));
        Assert.True(ctx.Services.TryGet(out IShadowSlot? shadowSlot));

        var urp = FakeUnityObject.CreateLive<Camera>();
        var prop = new NamespacedId("modsbase", "shadow-distance");
        Handle handle = slots!.Identify(urp, prop);

        PortResult<ILease?> cap12 = ctx
            .Leases.For(SdkLeaseKeys.ShadowDistance)
            .TryAcquire(handle, 12f);
        PortResult<ILease?> cap18 = ctx
            .Leases.For(SdkLeaseKeys.ShadowDistance)
            .TryAcquire(handle, 18f);
        Assert.True(cap12.IsReady);
        Assert.True(cap18.IsReady);

        // Active 12f lease caps a 16f Begin request down to 12f.
        ShadowGrant g1 = shadowSlot!.Begin(handle, authored: 50f, cap: 16f);
        Assert.True(g1.Accepted);
        Assert.Equal(12f, g1.EffectiveDistance);
        ShadowRestore r1 = shadowSlot.End(handle, g1.Generation, current: 12f);
        Assert.True(r1.ShouldRestore);
        Assert.Equal(50f, r1.AuthoredDistance);

        // Releasing 12f restores next lowest active cap (18f); releasing 18f restores authored (50f).
        cap12.Value!.Dispose();
        ShadowGrant g2 = shadowSlot.Begin(handle, authored: 50f, cap: 24f);
        Assert.Equal(18f, g2.EffectiveDistance);
        Assert.True(shadowSlot.End(handle, g2.Generation, current: 18f).ShouldRestore);

        // Foreign write during End invalidates slot and all active lease tokens on handle.
        ShadowGrant g3 = shadowSlot.Begin(handle, authored: 50f, cap: 24f);
        Assert.Equal(18f, g3.EffectiveDistance);
        ShadowRestore takeover = shadowSlot.End(handle, g3.Generation, current: 35f);
        Assert.False(takeover.ShouldRestore);
        Assert.False(cap18.Value!.IsCurrent);

        cap18.Value.Dispose();
        Assert.Equal(
            PortStatus.Stale,
            ctx.Leases.For(SdkLeaseKeys.ShadowDistance).TryAcquire(handle, 15f).Status
        );
        Assert.False(shadowSlot.Begin(handle, authored: 50f, cap: 15f).Accepted);

        // Fresh Identify mints a new handle that succeeds cleanly.
        Handle fresh = slots.Identify(urp, prop);
        Assert.NotEqual(handle, fresh);
        ShadowGrant g4 = shadowSlot.Begin(fresh, authored: 50f, cap: 50f);
        Assert.True(g4.Accepted);
        Assert.Equal(50f, g4.EffectiveDistance);
        Assert.True(shadowSlot.End(fresh, g4.Generation, current: 50f).ShouldRestore);
    }

    [Fact]
    public void PruningDestroyedPipelinesClearsShadowSlotsAndInvalidatesActiveLeases()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        broker.RegisterExclusive(SdkLeaseKeys.SharedMesh);
        broker.RegisterChannel(SdkLeaseKeys.ShadowDistance, shadowSlot);

        var shadowProp = new NamespacedId("modsbase", "shadow-distance");
        var meshProp = new NamespacedId("modsbase", "shared-mesh");
        var owner = new NamespacedId("org.alpha", "writer");

        // 1. 10,000 pipelines destroyed between Begin and Restore leave 0 entries in _slots after prune.
        using (var scope = new TeardownScope())
        {
            _ = broker.CreateScoped(scope, static () => true);
            for (int i = 0; i < 10_000; i++)
            {
                var pipeline = FakeUnityObject.CreateLive<Camera>();
                Handle handle = slots.Identify(pipeline, shadowProp);
                ShadowGrant grant = shadowSlot.Begin(handle, authored: 50f, cap: 20f);
                Assert.True(grant.Accepted);
                FakeUnityObject.MarkDestroyed(pipeline);
            }
        }

        Assert.Equal(0, slots.ReverseEntryCount);
        Assert.Equal(0, shadowSlot.SlotCount);

        // 2. Destroying a leased target and pruning via another context invalidates active leases immediately.
        using var holderScope = new TeardownScope();
        ILeaseBroker holder = broker.CreateScoped(holderScope, static () => true);
        var filter = FakeUnityObject.CreateLive<MeshFilter>();
        Handle meshHandle = slots.Identify(filter, meshProp);
        Handle shadowHandle = slots.Identify(filter, shadowProp);
        PortResult<ILease?> meshLease = holder
            .For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(meshHandle, owner);
        PortResult<ILease?> capLease = holder
            .For(SdkLeaseKeys.ShadowDistance)
            .TryAcquire(shadowHandle, 12f);
        Assert.True(meshLease.Value!.IsCurrent);
        Assert.True(capLease.Value!.IsCurrent);

        FakeUnityObject.MarkDestroyed(filter);
        using (var triggerScope = new TeardownScope())
        {
            _ = broker.CreateScoped(triggerScope, static () => true);
        }

        Assert.False(meshLease.Value.IsCurrent);
        Assert.False(capLease.Value.IsCurrent);
        Assert.Equal(0, broker.ActiveLeaseCount);
        Assert.Equal(0, shadowSlot.SlotCount);
    }

    [Fact]
    public void WarmedUncappedShadowSlotBeginEndAllocatesZeroBytesAcrossTenThousandCalls()
    {
        var broker = new LeaseBroker();
        var shadowSlot = new ShadowSlotBroker();
        var slots = new ResourceSlotRegistry(broker, shadowSlot);
        var pipeline = FakeUnityObject.CreateLive<Camera>();
        Handle handle = slots.Identify(pipeline, new NamespacedId("modsbase", "shadow-distance"));

        RunShadowBeginEndLoop(shadowSlot, handle, 10_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        RunShadowBeginEndLoop(shadowSlot, handle, 10_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunShadowBeginEndLoop(
        ShadowSlotBroker shadowSlot,
        Handle handle,
        int iterations
    )
    {
        for (int i = 0; i < iterations; i++)
        {
            ShadowGrant grant = shadowSlot.Begin(handle, authored: 50f, cap: 50f);
            _ = shadowSlot.End(handle, grant.Generation, current: grant.EffectiveDistance);
        }
    }
}
