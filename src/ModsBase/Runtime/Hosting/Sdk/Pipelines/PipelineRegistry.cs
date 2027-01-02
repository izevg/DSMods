using System;
using System.Collections.Generic;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;

internal sealed class PipelineRegistry(ManualLogSource? log)
{
    private readonly object _gate = new();
    private readonly Dictionary<
        NamespacedId,
        (Type Context, Type Result, object Instance)
    > _items = [];

    internal IPipelineRegistry CreateScoped(
        int loadIndex,
        string modId,
        string moduleId,
        TeardownScope scope,
        Func<bool> isOpen
    ) => new ScopedRegistry(this, loadIndex, modId, moduleId, scope, isOpen);

    private Pipeline<TContext, TResult> DefineCore<TContext, TResult>(
        NamespacedId id,
        string ownerModId,
        PipelineNext<TContext, TResult> terminal,
        TeardownScope scope
    )
    {
        if (id.IsDefault)
        {
            throw new ArgumentException("Pipeline id cannot be default.", nameof(id));
        }

        lock (_gate)
        {
            if (_items.ContainsKey(id))
            {
                throw new InvalidOperationException($"Pipeline '{id}' is already defined.");
            }

            var pipeline = new Pipeline<TContext, TResult>(_gate, log, id, ownerModId, terminal);
            _items.Add(id, (typeof(TContext), typeof(TResult), pipeline));
            scope.Register(() => Remove(id, pipeline));
            return pipeline;
        }
    }

    private Pipeline<TContext, TResult>? FindCore<TContext, TResult>(NamespacedId id)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(id, out var existing))
            {
                return null;
            }

            if (existing.Context != typeof(TContext) || existing.Result != typeof(TResult))
            {
                throw new InvalidOperationException(
                    $"Pipeline '{id}' has mismatched signature ({existing.Context.Name} -> {existing.Result.Name})."
                );
            }

            return (Pipeline<TContext, TResult>)existing.Instance;
        }
    }

    private void Remove(NamespacedId id, object expected)
    {
        lock (_gate)
        {
            if (
                _items.TryGetValue(id, out var current)
                && ReferenceEquals(current.Instance, expected)
            )
            {
                _items.Remove(id);
            }

            if (expected is IInvalidatablePipeline invalidatable)
            {
                invalidatable.InvalidateLocked();
            }
        }
    }

    private sealed class ScopedRegistry(
        PipelineRegistry registry,
        int loadIndex,
        string modId,
        string moduleId,
        TeardownScope scope,
        Func<bool> isOpen
    ) : IPipelineRegistry
    {
        public IPipeline<TContext, TResult> Define<TContext, TResult>(
            PipelineKey<TContext, TResult> key,
            PipelineNext<TContext, TResult> terminal
        )
        {
            if (!isOpen())
            {
                throw new ObjectDisposedException(nameof(IPipelineRegistry));
            }

            Pipeline<TContext, TResult> core = registry.DefineCore(key.Id, modId, terminal, scope);
            return new ScopedPipeline<TContext, TResult>(
                core,
                loadIndex,
                modId,
                moduleId,
                scope,
                isOpen
            );
        }

        public IDecorators<TContext, TResult> For<TContext, TResult>(
            PipelineKey<TContext, TResult> key
        )
        {
            if (!isOpen())
            {
                throw new ObjectDisposedException(nameof(IPipelineRegistry));
            }

            Pipeline<TContext, TResult>? core = registry.FindCore<TContext, TResult>(key.Id);
            return core is null
                ? new MissingDecorators<TContext, TResult>()
                : new ScopedDecorators<TContext, TResult>(
                    core,
                    loadIndex,
                    modId,
                    moduleId,
                    scope,
                    isOpen
                );
        }
    }

    private sealed class ScopedPipeline<TContext, TResult>(
        Pipeline<TContext, TResult> core,
        int loadIndex,
        string modId,
        string moduleId,
        TeardownScope scope,
        Func<bool> isOpen
    ) : IPipeline<TContext, TResult>
    {
        public PortStatus Add(
            EventPriority priority,
            PipelineDecorator<TContext, TResult> decorator
        ) =>
            !isOpen()
                ? PortStatus.WrongPhase
                : core.Add(loadIndex, modId, moduleId, priority, decorator, scope);

        public TResult Invoke(TContext context)
        {
            if (!isOpen())
            {
                throw new ObjectDisposedException(nameof(IPipeline<TContext, TResult>));
            }

            return core.Invoke(context);
        }
    }

    private sealed class ScopedDecorators<TContext, TResult>(
        Pipeline<TContext, TResult> core,
        int loadIndex,
        string modId,
        string moduleId,
        TeardownScope scope,
        Func<bool> isOpen
    ) : IDecorators<TContext, TResult>
    {
        public PortStatus Add(
            EventPriority priority,
            PipelineDecorator<TContext, TResult> decorator
        ) =>
            !isOpen()
                ? PortStatus.WrongPhase
                : core.Add(loadIndex, modId, moduleId, priority, decorator, scope);
    }

    private sealed class MissingDecorators<TContext, TResult> : IDecorators<TContext, TResult>
    {
        public PortStatus Add(
            EventPriority priority,
            PipelineDecorator<TContext, TResult> decorator
        ) => PortStatus.Missing;
    }
}
