using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;

internal sealed class EventBus(ManualLogSource? log)
{
    internal const int MaxDispatchDepth = 8;

    private static readonly Assembly SystemEventAssembly = typeof(IEventBus).Assembly;

    private readonly object _gate = new();
    private readonly Dictionary<Type, (object Channel, string? Owner)> _channels = [];
    private int _dispatchDepth;

    internal IEventBus CreateScoped(
        int loadIndex,
        string modId,
        string moduleId,
        TeardownScope scope,
        Func<bool> isOpen,
        Assembly? ownerAssembly = null
    ) => new ScopedEventBus(this, loadIndex, modId, moduleId, scope, isOpen, ownerAssembly);

    internal EventOutcome PublishHost<T>(in T value)
        where T : struct
    {
        EventChannel<T> channel = GetOrCreateChannel<T>(owner: "$modsbase.host");
        return channel.Publish(in value);
    }

    internal void EnterDispatch(string channelName)
    {
        if (_dispatchDepth >= MaxDispatchDepth)
        {
            throw new InvalidOperationException(
                $"Event bus exceeded maximum dispatch nesting depth {MaxDispatchDepth} on '{channelName}'."
            );
        }

        _dispatchDepth++;
    }

    internal void ExitDispatch() => _dispatchDepth--;

    private EventChannel<T> GetOrCreateChannel<T>(string? owner)
        where T : struct
    {
        lock (_gate)
        {
            if (_channels.TryGetValue(typeof(T), out (object Channel, string? Owner) existing))
            {
                return (EventChannel<T>)existing.Channel;
            }

            var created = new EventChannel<T>(this, log, typeof(T).FullName ?? typeof(T).Name);
            _channels.Add(typeof(T), (created, owner));
            return created;
        }
    }

    private EventChannel<T> RequirePublishChannel<T>(string publisher, Assembly? ownerAssembly)
        where T : struct
    {
        if (ReferenceEquals(typeof(T).Assembly, SystemEventAssembly))
        {
            throw new InvalidOperationException(
                $"System event '{typeof(T).Name}' can only be published by the host."
            );
        }

        VerifyEventAssembly<T>(publisher, ownerAssembly);
        lock (_gate)
        {
            if (_channels.TryGetValue(typeof(T), out (object Channel, string? Owner) existing))
            {
                if (existing.Owner is null)
                {
                    _channels[typeof(T)] = (existing.Channel, publisher);
                }
                else if (!string.Equals(existing.Owner, publisher, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Event channel '{typeof(T).Name}' is owned by '{existing.Owner}', not '{publisher}'."
                    );
                }

                return (EventChannel<T>)existing.Channel;
            }

            var created = new EventChannel<T>(this, log, typeof(T).FullName ?? typeof(T).Name);
            _channels.Add(typeof(T), (created, publisher));
            return created;
        }
    }

    private static void VerifyEventAssembly<T>(string publisher, Assembly? ownerAssembly)
    {
        if (ownerAssembly is null || !ReferenceEquals(typeof(T).Assembly, ownerAssembly))
        {
            throw new InvalidOperationException(
                $"Publisher '{publisher}' is not authorized to publish event payload '{typeof(T).Name}'."
            );
        }
    }

    private sealed class ScopedEventBus : IEventBus
    {
        private readonly EventBus _bus;
        private readonly int _loadIndex;
        private readonly string _modId;
        private readonly string _moduleId;
        private readonly Func<bool> _isOpen;
        private readonly Assembly? _ownerAssembly;
        private readonly object _gate = new();
        private readonly HashSet<EventSubscription> _owned = [];

        internal ScopedEventBus(
            EventBus bus,
            int loadIndex,
            string modId,
            string moduleId,
            TeardownScope scope,
            Func<bool> isOpen,
            Assembly? ownerAssembly
        )
        {
            _bus = bus;
            _loadIndex = loadIndex;
            _modId = modId;
            _moduleId = moduleId;
            _isOpen = isOpen;
            _ownerAssembly = ownerAssembly;
            scope.Register(ReleaseAll);
        }

        public EventSubscription Subscribe<T>(EventPriority priority, EventListener<T> listener)
            where T : struct
        {
            if (!_isOpen())
            {
                throw new ObjectDisposedException(nameof(IEventBus));
            }

            EventChannel<T> channel = _bus.GetOrCreateChannel<T>(owner: null);
            EventSubscription? subscription = null;
            EventToken token = channel.Subscribe(
                _loadIndex,
                _modId,
                _moduleId,
                priority,
                listener,
                _ =>
                {
                    EventSubscription? current = System.Threading.Volatile.Read(ref subscription);
                    if (current is not null)
                    {
                        Untrack(current);
                        current.Dispose();
                    }
                }
            );
            subscription = new EventSubscription(token.Deactivate);
            Track(subscription);
            return subscription;
        }

        public EventOutcome Publish<T>(in T value)
            where T : struct
        {
            if (!_isOpen())
            {
                throw new ObjectDisposedException(nameof(IEventBus));
            }

            EventChannel<T> channel = _bus.RequirePublishChannel<T>(_modId, _ownerAssembly);
            return channel.Publish(in value);
        }

        private void Track(EventSubscription subscription)
        {
            lock (_gate)
            {
                _owned.Add(subscription);
            }
        }

        private void Untrack(EventSubscription subscription)
        {
            lock (_gate)
            {
                _owned.Remove(subscription);
            }
        }

        private void ReleaseAll()
        {
            EventSubscription[] subscriptions;
            lock (_gate)
            {
                if (_owned.Count == 0)
                {
                    return;
                }

                subscriptions = new EventSubscription[_owned.Count];
                _owned.CopyTo(subscriptions);
                _owned.Clear();
            }

            for (int i = 0; i < subscriptions.Length; i++)
            {
                subscriptions[i].Dispose();
            }
        }
    }
}
