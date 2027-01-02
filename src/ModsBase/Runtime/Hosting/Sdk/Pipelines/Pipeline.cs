using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;

internal interface IInvalidatablePipeline
{
    void InvalidateLocked();
}

internal sealed class Pipeline<TContext, TResult> : IInvalidatablePipeline
{
    private const int MaxDepth = 8;

    private sealed class Entry(
        EventPriority priority,
        int loadIndex,
        string modId,
        string moduleId,
        long order,
        PipelineDecorator<TContext, TResult> decorator
    )
    {
        internal EventPriority Priority { get; } = priority;
        internal int LoadIndex { get; } = loadIndex;
        internal string ModId { get; } = modId;
        internal string ModuleId { get; } = moduleId;
        internal long Order { get; } = order;
        internal PipelineDecorator<TContext, TResult> Decorator { get; } = decorator;
        internal bool Active { get; set; } = true;
    }

    private sealed class StepNode
    {
        private readonly Pipeline<TContext, TResult> _owner;
        private readonly Entry _entry;
        private readonly StepNode? _nextNode;
        private readonly PipelineFrame<TResult>[] _frames;
        private readonly PipelineNext<TContext, TResult> _nextCallback;

        internal StepNode(Pipeline<TContext, TResult> owner, Entry entry, StepNode? nextNode)
        {
            _owner = owner;
            _entry = entry;
            _nextNode = nextNode;
            _frames = new PipelineFrame<TResult>[MaxDepth];
            for (int i = 0; i < MaxDepth; i++)
            {
                _frames[i] = new PipelineFrame<TResult>();
            }

            _nextCallback = InvokeNext;
        }

        [SuppressMessage(
            "Design",
            "CA1031",
            Justification = "Faulting decorator must be disabled and bypassed without losing downstream results or terminal errors."
        )]
        internal TResult Execute(TContext context)
        {
            if (!_entry.Active)
            {
                return InvokeDownstream(context);
            }

            PipelineFrame<TResult> frame = _frames[_owner._depth - 1];
            frame.Reset();
            frame.Active = true;
            TResult output = default!;
            Exception? decoratorError = null;
            bool propagatedTerminal = false;
            try
            {
                output = _entry.Decorator(context, _nextCallback);
            }
            catch (Exception error) when (!CallbackFaults.IsFatal(error))
            {
                if (ReferenceEquals(error, frame.TerminalError))
                {
                    propagatedTerminal = true;
                }
                else
                {
                    decoratorError = error;
                }
            }
            finally
            {
                frame.Active = false;
            }

            return CompleteExecution(context, frame, output, decoratorError, propagatedTerminal);
        }

        private TResult CompleteExecution(
            TContext context,
            PipelineFrame<TResult> frame,
            TResult output,
            Exception? decoratorError,
            bool propagatedTerminal
        )
        {
            if (decoratorError is not null)
            {
                DisableDecorator(decoratorError);
            }
            else if (frame.DoubleNext)
            {
                DisableDecorator(
                    new InvalidOperationException("Pipeline next() may only be called once.")
                );
            }
            else if (frame.TerminalError is not null && !propagatedTerminal)
            {
                DisableDecorator(
                    new InvalidOperationException(
                        "Decorator attempted to swallow a terminal pipeline exception."
                    )
                );
            }

            if (frame.TerminalError is not null)
            {
                ExceptionDispatchInfo.Capture(frame.TerminalError).Throw();
            }

            if (decoratorError is not null || frame.DoubleNext)
            {
                if (frame.Completed)
                {
                    return frame.NextResult;
                }

                frame.Entered = true;
                return InvokeDownstream(context);
            }

            if (!frame.Completed)
            {
                DisableDecorator(
                    new InvalidOperationException("Decorator returned without calling next().")
                );
                frame.Entered = true;
                return InvokeDownstream(context);
            }

            return output;
        }

        private TResult InvokeNext(TContext context)
        {
            int depth = _owner._depth;
            if (depth <= 0)
            {
                throw new InvalidOperationException("Pipeline next() called outside invocation.");
            }

            PipelineFrame<TResult> frame = _frames[depth - 1];
            if (!frame.Active)
            {
                throw new InvalidOperationException(
                    "Pipeline next() cannot be invoked after its decorator step has returned."
                );
            }

            if (frame.Entered)
            {
                frame.DoubleNext = true;
                throw new InvalidOperationException("Pipeline next() may only be called once.");
            }

            frame.Entered = true;
            try
            {
                TResult downstream = InvokeDownstream(context);
                frame.NextResult = downstream;
                frame.Completed = true;
                return downstream;
            }
            catch (Exception error) when (!CallbackFaults.IsFatal(error))
            {
                frame.TerminalError = error;
                throw;
            }
        }

        private TResult InvokeDownstream(TContext context) =>
            _nextNode is not null ? _nextNode.Execute(context) : _owner._terminal(context);

        private void DisableDecorator(Exception error)
        {
            _entry.Active = false;
            CallbackFaults.Report(_owner._log, _entry.ModId, _owner._name, "pipeline", error);
        }
    }

    private readonly object _gate;
    private readonly ManualLogSource? _log;
    private readonly string _name;
    private readonly PipelineNext<TContext, TResult> _terminal;
    private readonly List<Entry> _entries = [];
    private StepNode? _head;
    private long _nextOrder;
    private int _depth;
    private bool _dirty;
    private bool _invalidated;

    internal Pipeline(
        object gate,
        ManualLogSource? log,
        NamespacedId id,
        string ownerModId,
        PipelineNext<TContext, TResult> terminal
    )
    {
        _gate = gate;
        _log = log;
        _name = id.ToString();
        OwnerModId = ownerModId;
        _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
    }

    internal string OwnerModId { get; }

    public void InvalidateLocked()
    {
        _invalidated = true;
        _entries.Clear();
        RebuildOrDefer();
    }

    internal PortStatus Add(
        int loadIndex,
        string modId,
        string moduleId,
        EventPriority priority,
        PipelineDecorator<TContext, TResult> decorator,
        TeardownScope scope
    )
    {
        Entry entry;
        lock (_gate)
        {
            if (_invalidated)
            {
                return PortStatus.Missing;
            }

            if (decorator is null || priority == EventPriority.Monitor)
            {
                return PortStatus.Invalid;
            }

            entry = new Entry(priority, loadIndex, modId, moduleId, ++_nextOrder, decorator);
            _entries.Add(entry);
            _entries.Sort(CompareEntries);
            RebuildOrDefer();
        }

        scope.Register(() => Remove(entry));
        return PortStatus.Ready;
    }

    internal TResult Invoke(TContext context)
    {
        if (_depth >= MaxDepth)
        {
            throw new InvalidOperationException(
                $"Pipeline '{_name}' exceeded maximum reentrancy depth {MaxDepth}."
            );
        }

        StepNode? head = _head;
        _depth++;
        try
        {
            return head is not null ? head.Execute(context) : _terminal(context);
        }
        finally
        {
            _depth--;
            if (_depth == 0 && _dirty)
            {
                lock (_gate)
                {
                    Rebuild();
                }
            }
        }
    }

    private void Remove(Entry entry)
    {
        entry.Active = false;
        lock (_gate)
        {
            if (_invalidated)
            {
                return;
            }

            _entries.Remove(entry);
            RebuildOrDefer();
        }
    }

    private void RebuildOrDefer()
    {
        if (_depth == 0)
        {
            Rebuild();
        }
        else
        {
            _dirty = true;
        }
    }

    private void Rebuild()
    {
        _dirty = false;
        StepNode? current = null;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (_entries[i].Active)
            {
                current = new StepNode(this, _entries[i], current);
            }
        }

        _head = current;
    }

    private static int CompareEntries(Entry left, Entry right)
    {
        int order = left.Priority.CompareTo(right.Priority);
        if (order != 0)
        {
            return order;
        }

        order = left.LoadIndex.CompareTo(right.LoadIndex);
        if (order != 0)
        {
            return order;
        }

        order = StringComparer.Ordinal.Compare(left.ModId, right.ModId);
        if (order != 0)
        {
            return order;
        }

        order = StringComparer.Ordinal.Compare(left.ModuleId, right.ModuleId);
        return order != 0 ? order : left.Order.CompareTo(right.Order);
    }
}
