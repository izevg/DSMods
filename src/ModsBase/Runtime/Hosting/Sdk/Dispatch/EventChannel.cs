using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;

internal sealed class EventChannel<T>(EventBus bus, ManualLogSource? log, string name)
    where T : struct
{
    private readonly struct Entry(
        EventPriority priority,
        int loadIndex,
        string modId,
        string moduleId,
        long order,
        EventListener<T> listener,
        EventToken token
    )
    {
        internal EventPriority Priority { get; } = priority;
        internal int LoadIndex { get; } = loadIndex;
        internal string ModId { get; } = modId;
        internal string ModuleId { get; } = moduleId;
        internal long Order { get; } = order;
        internal EventListener<T> Listener { get; } = listener;
        internal EventToken Token { get; } = token;
    }

    private static readonly bool IsCancellable = typeof(ICancellableEvent).IsAssignableFrom(
        typeof(T)
    );

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];
    private Entry[] _snapshot = Array.Empty<Entry>();
    private long _nextOrder;
    private int _depth;
    private bool _dirty;

    internal EventToken Subscribe(
        int loadIndex,
        string modId,
        string moduleId,
        EventPriority priority,
        EventListener<T> listener,
        Action<EventToken>? onRemoved = null
    )
    {
        if (listener is null)
        {
            throw new ArgumentNullException(nameof(listener));
        }

        EventToken? token = null;
        token = new EventToken(() =>
        {
            Remove(token!);
            onRemoved?.Invoke(token!);
        });
        lock (_gate)
        {
            _entries.Add(
                new Entry(priority, loadIndex, modId, moduleId, ++_nextOrder, listener, token)
            );
            _entries.Sort(CompareEntries);
            if (_depth == 0)
            {
                _snapshot = _entries.ToArray();
            }
            else
            {
                _dirty = true;
            }
        }

        return token;
    }

    internal EventOutcome Publish(in T value)
    {
        if (IsCancellable && _depth > 0)
        {
            throw new InvalidOperationException(
                $"Re-entrant publish into cancellable event channel '{name}' is not allowed."
            );
        }

        bus.EnterDispatch(name);
        Entry[] snapshot = _snapshot;
        _depth++;
        try
        {
            return DispatchSnapshot(snapshot, in value);
        }
        finally
        {
            _depth--;
            bus.ExitDispatch();
            if (_depth == 0 && _dirty)
            {
                Compact();
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Isolate non-fatal listener exceptions and disable only the faulting listener."
    )]
    private EventOutcome DispatchSnapshot(Entry[] snapshot, in T value)
    {
        EventOutcome outcome = default;
        for (int i = 0; i < snapshot.Length; i++)
        {
            Entry entry = snapshot[i];
            if (!entry.Token.Active)
            {
                continue;
            }

            bool monitor = entry.Priority == EventPriority.Monitor;
            if (outcome.Cancelled && !monitor)
            {
                continue;
            }

            try
            {
                EventDecision decision = entry.Listener(in value, in outcome);
                if (!monitor && IsCancellable && !outcome.Cancelled && decision.Cancel)
                {
                    outcome = new EventOutcome(true, entry.ModId, decision.Reason);
                }
            }
            catch (Exception error) when (!CallbackFaults.IsFatal(error))
            {
                entry.Token.Deactivate();
                CallbackFaults.Report(log, entry.ModId, name, "dispatch", error);
            }
        }

        return outcome;
    }

    private void Remove(EventToken token)
    {
        lock (_gate)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_entries[i].Token, token))
                {
                    _entries.RemoveAt(i);
                    break;
                }
            }

            if (_depth == 0)
            {
                _snapshot = _entries.ToArray();
            }
            else
            {
                _dirty = true;
            }
        }
    }

    private void Compact()
    {
        lock (_gate)
        {
            _dirty = false;
            _snapshot = _entries.ToArray();
        }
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
