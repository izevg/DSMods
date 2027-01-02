using System;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Hosting;

public interface IModContext
{
    string ModId { get; }

    Version ApiVersion { get; }

    IServiceRegistry Services { get; }

    IEventBus Events { get; }

    IPipelineRegistry Pipelines { get; }

    IRegistryHub Registries { get; }

    ILeaseBroker Leases { get; }

    IScheduler Scheduler { get; }

    void OnTeardown(Action cleanup);
}

public interface IWorldContext : IModContext
{
    long Epoch { get; }

    CancellationToken Stopping { get; }
}
