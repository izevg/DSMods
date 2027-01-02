using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

[StructLayout(LayoutKind.Auto)]
public readonly record struct PipelineKey<TContext, TResult>(NamespacedId Id)
{
    public NamespacedId Id { get; } = Id;
}

public interface IDecorators<TContext, TResult>
{
    PortStatus Add(EventPriority priority, PipelineDecorator<TContext, TResult> decorator);
}

public interface IPipeline<TContext, TResult> : IDecorators<TContext, TResult>
{
    TResult Invoke(TContext context);
}

public interface IPipelineRegistry
{
    IPipeline<TContext, TResult> Define<TContext, TResult>(
        PipelineKey<TContext, TResult> key,
        PipelineNext<TContext, TResult> terminal
    );

    IDecorators<TContext, TResult> For<TContext, TResult>(PipelineKey<TContext, TResult> key);
}
