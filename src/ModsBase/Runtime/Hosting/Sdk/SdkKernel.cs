using System;
using System.Reflection;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Scheduling;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk;

internal sealed class SdkKernel : IDisposable
{
    private readonly LazyMeshLodFacade _lodFacade;
    private bool _disposed;

    internal SdkKernel(
        ManualLogSource? log,
        Version apiVersion,
        string cacheDirectory,
        Func<int>? getFrame = null,
        Func<long>? getTimestamp = null
    )
    {
        ApiVersion = apiVersion;
        Services = new ServiceRegistry(apiVersion);
        Events = new EventBus(log);
        Pipelines = new PipelineRegistry(log);
        Registries = new RegistryHub();
        Leases = new LeaseBroker();
        ShadowSlot = new ShadowSlotBroker();
        ResourceSlots = new ResourceSlotRegistry(Leases, ShadowSlot);
        Scheduler = new FrameScheduler(getFrame: getFrame, getTimestamp: getTimestamp);
        var lodRuntime = new Lazy<AsyncMeshLodRuntime>(
            () =>
                new AsyncMeshLodRuntime(
                    cacheDirectory,
                    log is null ? null : log.LogInfo,
                    log is null ? null : log.LogWarning
                ),
            isThreadSafe: true
        );
        _lodFacade = new LazyMeshLodFacade(lodRuntime);

        Leases.RegisterExclusive(SdkLeaseKeys.CounterGeometry);
        Leases.RegisterExclusive(SdkLeaseKeys.SharedMesh);
        Leases.RegisterChannel(SdkLeaseKeys.ShadowDistance, ShadowSlot);
        DefaultPorts.Register(Services);
        Services.RegisterActive<IResourceSlots>(
            "resource-slots",
            ResourceSlots,
            CapabilityAccess.Lease,
            trustedOnly: true
        );
        Services.RegisterActive<IShadowSlot>(
            "shadow-slot",
            ShadowSlot,
            CapabilityAccess.Lease,
            trustedOnly: true
        );
        Services.RegisterActive<IAsyncMeshLodRuntime>(
            "async-mesh-lod",
            _lodFacade,
            CapabilityAccess.Schedule | CapabilityAccess.Lease,
            trustedOnly: true
        );
        Services.SealSystem();
    }

    internal Version ApiVersion { get; }
    internal ServiceRegistry Services { get; }
    internal EventBus Events { get; }
    internal PipelineRegistry Pipelines { get; }
    internal RegistryHub Registries { get; }
    internal LeaseBroker Leases { get; }
    internal ResourceSlotRegistry ResourceSlots { get; }
    internal ShadowSlotBroker ShadowSlot { get; }
    internal FrameScheduler Scheduler { get; }

    internal ModContext CreateContext(
        string modId,
        string moduleId,
        int loadIndex,
        bool trusted,
        TeardownScope? externalScope = null,
        Assembly? ownerAssembly = null
    ) => new(this, modId, moduleId, loadIndex, trusted, externalScope, ownerAssembly);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lodFacade.Dispose();
    }

    private sealed class LazyMeshLodFacade(Lazy<AsyncMeshLodRuntime> runtime) : IAsyncMeshLodRuntime
    {
        public bool HasActiveReadback => runtime.IsValueCreated && runtime.Value.HasActiveReadback;

        public Domain.Sdk.PortResult<long> TrySubmit(MeshLodRequest request) =>
            runtime.Value.TrySubmit(request);

        public void Pump(int frame)
        {
            if (runtime.IsValueCreated)
            {
                runtime.Value.Pump(frame);
            }
        }

        public void Cancel(long ticket)
        {
            if (runtime.IsValueCreated)
            {
                runtime.Value.Cancel(ticket);
            }
        }

        public void Dispose()
        {
            if (runtime.IsValueCreated)
            {
                runtime.Value.Dispose();
            }
        }
    }
}
