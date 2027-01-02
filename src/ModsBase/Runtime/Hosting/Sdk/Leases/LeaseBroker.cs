using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;

internal sealed class LeaseBroker
{
    internal interface IHandleInvalidatable
    {
        int ActiveCount { get; }

        void Invalidate(Handle handle);
    }

    internal interface ILeaseChannel<TKey, TRequest> : IHandleInvalidatable
        where TKey : notnull
    {
        PortResult<ILease?> TryAcquire(TKey key, TRequest request, ScopedBroker owner);
    }

    private readonly object _gate = new();
    private readonly Dictionary<NamespacedId, (Type Key, Type Request, object Channel)> _channels =
    [];
    private Func<Handle, bool>? _isHandleLive;
    private Action<bool>? _onQuiescent;

    internal void AttachHandleValidator(Func<Handle, bool> validator) => _isHandleLive = validator;

    internal void AttachQuiescentHook(Action<bool> hook) => _onQuiescent = hook;

    internal bool IsHandleLive(Handle handle) =>
        handle.Slot > 0 && (_isHandleLive is null || _isHandleLive(handle));

    internal void NotifyLeaseReleased(bool forceSweep = false)
    {
        Action<bool>? hook = _onQuiescent;
        if (hook is not null && (forceSweep || ActiveLeaseCount == 0))
        {
            hook(forceSweep);
        }
    }

    internal int ActiveLeaseCount
    {
        get
        {
            lock (_gate)
            {
                int count = 0;
                foreach (var entry in _channels.Values)
                {
                    if (entry.Channel is IHandleInvalidatable channel)
                    {
                        count += channel.ActiveCount;
                    }
                }

                return count;
            }
        }
    }

    internal void RegisterExclusive<TKey, TRequest>(LeaseKey<TKey, TRequest> key)
        where TKey : notnull => RegisterChannel(key, new ExclusiveChannel<TKey, TRequest>(this));

    internal void RegisterChannel<TKey, TRequest>(
        LeaseKey<TKey, TRequest> key,
        ILeaseChannel<TKey, TRequest> channel
    )
        where TKey : notnull
    {
        lock (_gate)
        {
            if (_channels.ContainsKey(key.Channel))
            {
                throw new InvalidOperationException(
                    $"Lease channel '{key.Channel}' is already registered."
                );
            }

            _channels.Add(key.Channel, (typeof(TKey), typeof(TRequest), channel));
        }
    }

    internal void InvalidateAll(Handle handle)
    {
        IHandleInvalidatable[] snapshot;
        lock (_gate)
        {
            var list = new List<IHandleInvalidatable>(_channels.Count);
            foreach (var entry in _channels.Values)
            {
                if (entry.Channel is IHandleInvalidatable invalidatable)
                {
                    list.Add(invalidatable);
                }
            }

            snapshot = list.ToArray();
        }

        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].Invalidate(handle);
        }
    }

    internal ILeaseBroker CreateScoped(TeardownScope scope, Func<bool> isOpen) =>
        new ScopedBroker(this, scope, isOpen);

    private ILeaseChannel<TKey, TRequest>? FindChannel<TKey, TRequest>(NamespacedId channel)
        where TKey : notnull
    {
        lock (_gate)
        {
            if (!_channels.TryGetValue(channel, out var entry))
            {
                return null;
            }

            if (entry.Key != typeof(TKey) || entry.Request != typeof(TRequest))
            {
                throw new InvalidOperationException(
                    $"Lease channel '{channel}' expects ({entry.Key.Name}, {entry.Request.Name})."
                );
            }

            return (ILeaseChannel<TKey, TRequest>)entry.Channel;
        }
    }

    private sealed class ExclusiveChannel<TKey, TRequest>(LeaseBroker broker)
        : ILeaseChannel<TKey, TRequest>
        where TKey : notnull
    {
        private readonly object _gate = new();
        private readonly Dictionary<TKey, LeaseToken> _active = [];
        private long _generation;

        public int ActiveCount
        {
            get
            {
                lock (_gate)
                {
                    return _active.Count;
                }
            }
        }

        public PortResult<ILease?> TryAcquire(TKey key, TRequest request, ScopedBroker owner)
        {
            if (key is Handle handle && !broker.IsHandleLive(handle))
            {
                Invalidate(handle);
                return new(PortStatus.Stale, null);
            }

            lock (_gate)
            {
                if (_active.TryGetValue(key, out LeaseToken? existing) && existing.IsCurrent)
                {
                    return new(PortStatus.Busy, null);
                }

                var token = new LeaseToken(
                    ++_generation,
                    released =>
                    {
                        Release(key, released);
                        owner.Untrack(released);
                        broker.NotifyLeaseReleased();
                    }
                );
                _active[key] = token;
                owner.Track(token);
                return new(PortStatus.Ready, token);
            }
        }

        public void Invalidate(Handle handle)
        {
            if (handle is not TKey typedKey)
            {
                return;
            }

            LeaseToken? removed = null;
            lock (_gate)
            {
                if (_active.Remove(typedKey, out LeaseToken? token))
                {
                    removed = token;
                }
            }

            removed?.Dispose();
        }

        private void Release(TKey key, LeaseToken token)
        {
            lock (_gate)
            {
                if (
                    _active.TryGetValue(key, out LeaseToken? current)
                    && ReferenceEquals(current, token)
                )
                {
                    _active.Remove(key);
                }
            }
        }
    }

    internal sealed class ScopedBroker : ILeaseBroker
    {
        private readonly LeaseBroker _broker;
        private readonly Func<bool> _isOpen;
        private readonly object _gate = new();
        private readonly HashSet<LeaseToken> _owned = [];

        internal ScopedBroker(LeaseBroker broker, TeardownScope scope, Func<bool> isOpen)
        {
            _broker = broker;
            _isOpen = isOpen;
            scope.Register(ReleaseAll);
        }

        public ILeaseBroker<TKey, TRequest> For<TKey, TRequest>(LeaseKey<TKey, TRequest> key)
            where TKey : notnull
        {
            if (!_isOpen())
            {
                throw new ObjectDisposedException(nameof(ILeaseBroker));
            }

            ILeaseChannel<TKey, TRequest>? channel = _broker.FindChannel<TKey, TRequest>(
                key.Channel
            );
            return channel is null
                ? new MissingChannel<TKey, TRequest>()
                : new ScopedChannel<TKey, TRequest>(channel, this, _isOpen);
        }

        internal void Track(LeaseToken token)
        {
            lock (_gate)
            {
                _owned.Add(token);
            }
        }

        internal void Untrack(LeaseToken token)
        {
            lock (_gate)
            {
                _owned.Remove(token);
            }
        }

        private void ReleaseAll()
        {
            LeaseToken[] tokens;
            lock (_gate)
            {
                if (_owned.Count == 0)
                {
                    tokens = Array.Empty<LeaseToken>();
                }
                else
                {
                    tokens = new LeaseToken[_owned.Count];
                    _owned.CopyTo(tokens);
                    _owned.Clear();
                }
            }

            for (int i = 0; i < tokens.Length; i++)
            {
                tokens[i].Dispose();
            }

            _broker.NotifyLeaseReleased(forceSweep: true);
        }
    }

    private sealed class ScopedChannel<TKey, TRequest>(
        ILeaseChannel<TKey, TRequest> channel,
        ScopedBroker owner,
        Func<bool> isOpen
    ) : ILeaseBroker<TKey, TRequest>
        where TKey : notnull
    {
        public PortResult<ILease?> TryAcquire(TKey key, TRequest request) =>
            !isOpen() ? new(PortStatus.WrongPhase, null) : channel.TryAcquire(key, request, owner);
    }

    private sealed class MissingChannel<TKey, TRequest> : ILeaseBroker<TKey, TRequest>
        where TKey : notnull
    {
        public PortResult<ILease?> TryAcquire(TKey key, TRequest request) =>
            new(PortStatus.Unavailable, null);
    }
}
