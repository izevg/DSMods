using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

internal sealed class EmptyQuery<TRequest, TResult> : IQuery<TRequest, TResult>
{
    internal static EmptyQuery<TRequest, TResult> Instance { get; } = new();

    private EmptyQuery() { }

    public PortResult<TResult> Read(TRequest request) => new(PortStatus.Unavailable, default!);
}

internal sealed class EmptyCommand<TRequest> : ICommand<TRequest>
{
    internal static EmptyCommand<TRequest> Instance { get; } = new();

    private EmptyCommand() { }

    public PortStatus Submit(TRequest request) => PortStatus.Unavailable;
}

internal sealed class EmptyDecorators<TContext, TResult> : IDecorators<TContext, TResult>
{
    internal static EmptyDecorators<TContext, TResult> Instance { get; } = new();

    private EmptyDecorators() { }

    public PortStatus Add(EventPriority priority, PipelineDecorator<TContext, TResult> decorator) =>
        PortStatus.Unavailable;
}

internal sealed class EmptyLeases<TKey, TRequest> : ILeaseBroker<TKey, TRequest>
    where TKey : notnull
{
    internal static EmptyLeases<TKey, TRequest> Instance { get; } = new();

    private EmptyLeases() { }

    public PortResult<ILease?> TryAcquire(TKey key, TRequest request) =>
        new(PortStatus.Unavailable, null);
}
