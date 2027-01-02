using System;
using System.Reflection;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk;

internal sealed class ModContext : IModContext, IDisposable
{
    private readonly TeardownScope _scope;
    private readonly bool _ownsScope;
    private readonly RegistryHub.RegistryTransaction _registryTransaction;
    private int _disposed;

    internal ModContext(
        SdkKernel kernel,
        string modId,
        string moduleId,
        int loadIndex,
        bool trusted,
        TeardownScope? externalScope = null,
        Assembly? ownerAssembly = null
    )
    {
        ModId = modId;
        ApiVersion = kernel.ApiVersion;
        _ownsScope = externalScope is null;
        _scope = externalScope ?? new TeardownScope();
        Func<bool> isOpen = () => Volatile.Read(ref _disposed) == 0;
        Services = kernel.Services.CreateScoped(modId, trusted, _scope, isOpen);
        Events = kernel.Events.CreateScoped(
            loadIndex,
            modId,
            moduleId,
            _scope,
            isOpen,
            ownerAssembly
        );
        Pipelines = kernel.Pipelines.CreateScoped(loadIndex, modId, moduleId, _scope, isOpen);
        _registryTransaction = kernel.Registries.CreateTransaction(modId, _scope, isOpen);
        Leases = kernel.Leases.CreateScoped(_scope, isOpen);
        Scheduler = kernel.Scheduler.CreateScoped(modId, _scope, isOpen);
    }

    public string ModId { get; }

    public Version ApiVersion { get; }

    public IServiceRegistry Services { get; }

    public IEventBus Events { get; }

    public IPipelineRegistry Pipelines { get; }

    public IRegistryHub Registries => _registryTransaction;

    public ILeaseBroker Leases { get; }

    public IScheduler Scheduler { get; }

    public void OnTeardown(Action cleanup)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(ModContext));
        }

        _scope.Register(cleanup ?? throw new ArgumentNullException(nameof(cleanup)));
    }

    internal void FreezeRegistries() => _registryTransaction.Freeze();

    internal void PublishRegistries() => _registryTransaction.Publish();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_ownsScope)
        {
            _scope.Dispose();
        }
    }
}
