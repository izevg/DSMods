using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using Object = UnityEngine.Object;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ShadowGrant(bool Accepted, float EffectiveDistance, long Generation)
{
    public bool Accepted { get; } = Accepted;

    public float EffectiveDistance { get; } = EffectiveDistance;

    public long Generation { get; } = Generation;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ShadowRestore(bool ShouldRestore, float AuthoredDistance)
{
    public bool ShouldRestore { get; } = ShouldRestore;

    public float AuthoredDistance { get; } = AuthoredDistance;
}

public interface IResourceSlots
{
    Handle Identify(Object target, NamespacedId property);

    void Invalidate(Handle handle);
}

public interface IShadowSlot
{
    ShadowGrant Begin(Handle target, float authored, float cap);

    ShadowRestore End(Handle target, long generation, float current);
}

public static class SdkLeaseKeys
{
    public static LeaseKey<Handle, NamespacedId> CounterGeometry { get; } =
        new(new NamespacedId("modsbase", "counter-geometry"));

    public static LeaseKey<Handle, NamespacedId> SharedMesh { get; } =
        new(new NamespacedId("modsbase", "shared-mesh"));

    public static LeaseKey<Handle, float> ShadowDistance { get; } =
        new(new NamespacedId("modsbase", "shadow-distance"));
}

internal sealed class ResourceSlotRegistry : IResourceSlots
{
    private const int InitialPruneThreshold = 256;

    private readonly LeaseBroker _broker;
    private readonly ShadowSlotBroker _shadowSlot;
    private readonly long _epoch;
    private readonly object _gate = new();
    private readonly ConditionalWeakTable<Object, Dictionary<NamespacedId, Handle>> _handles =
        new();
    private readonly Dictionary<
        Handle,
        (WeakReference<Object> Target, NamespacedId Property)
    > _reverse = [];
    private int _nextSlot;
    private int _nextPruneThreshold = InitialPruneThreshold;

    internal ResourceSlotRegistry(LeaseBroker broker, ShadowSlotBroker shadowSlot, long epoch = 1)
    {
        _broker = broker;
        _shadowSlot = shadowSlot;
        _epoch = epoch;
        _broker.AttachHandleValidator(IsLive);
        _broker.AttachQuiescentHook(PruneDead);
        _shadowSlot.AttachHandleValidator(IsLive);
        _shadowSlot.AttachInvalidator(Invalidate);
        _shadowSlot.AttachQuiescentHook(() => _broker.NotifyLeaseReleased(forceSweep: false));
    }

    internal int ReverseEntryCount
    {
        get
        {
            lock (_gate)
            {
                return _reverse.Count;
            }
        }
    }

    public Handle Identify(Object target, NamespacedId property)
    {
        if (target is null)
        {
            throw new ArgumentNullException(nameof(target));
        }

        if (property.IsDefault)
        {
            throw new ArgumentException("Property id cannot be default.", nameof(property));
        }

        if (IsDestroyed(target))
        {
            return default;
        }

        Handle result;
        List<Handle>? dead = null;
        lock (_gate)
        {
            if (_reverse.Count >= _nextPruneThreshold)
            {
                dead = PruneDeadLocked();
            }

            Dictionary<NamespacedId, Handle> perObject = _handles.GetOrCreateValue(target);
            if (
                perObject.TryGetValue(property, out Handle existing)
                && _reverse.ContainsKey(existing)
            )
            {
                result = existing;
            }
            else
            {
                result = new Handle(_epoch, ++_nextSlot, 1);
                perObject[property] = result;
                _reverse.Add(result, (new WeakReference<Object>(target), property));
            }
        }

        InvalidateDead(dead);
        return result;
    }

    public void Invalidate(Handle handle)
    {
        lock (_gate)
        {
            if (
                _reverse.Remove(handle, out var info)
                && info.Target.TryGetTarget(out Object? target)
                && _handles.TryGetValue(target, out Dictionary<NamespacedId, Handle>? perObject)
            )
            {
                perObject.Remove(info.Property);
            }
        }

        _broker.InvalidateAll(handle);
        _shadowSlot.Invalidate(handle);
    }

    internal bool IsLive(Handle handle)
    {
        if (handle.Slot <= 0)
        {
            return false;
        }

        bool becameDead = false;
        bool live;
        lock (_gate)
        {
            if (!_reverse.TryGetValue(handle, out var info))
            {
                live = false;
            }
            else if (!info.Target.TryGetTarget(out Object? target) || IsDestroyed(target))
            {
                _reverse.Remove(handle);
                becameDead = true;
                live = false;
            }
            else
            {
                live = true;
            }
        }

        if (becameDead)
        {
            _broker.InvalidateAll(handle);
            _shadowSlot.Invalidate(handle);
        }

        return live;
    }

    internal void PruneDead(bool force = true)
    {
        List<Handle>? dead = null;
        lock (_gate)
        {
            if (force || _reverse.Count >= _nextPruneThreshold)
            {
                dead = PruneDeadLocked();
            }
        }

        InvalidateDead(dead);
    }

    private List<Handle>? PruneDeadLocked()
    {
        if (_reverse.Count == 0)
        {
            _nextPruneThreshold = InitialPruneThreshold;
            return null;
        }

        List<Handle>? dead = null;
        foreach (var pair in _reverse)
        {
            if (!pair.Value.Target.TryGetTarget(out Object? target) || IsDestroyed(target))
            {
                (dead ??= []).Add(pair.Key);
            }
        }

        if (dead is not null)
        {
            for (int i = 0; i < dead.Count; i++)
            {
                _reverse.Remove(dead[i]);
            }
        }

        _nextPruneThreshold = Math.Max(InitialPruneThreshold, _reverse.Count * 2);
        return dead;
    }

    private void InvalidateDead(List<Handle>? dead)
    {
        if (dead is null)
        {
            return;
        }

        for (int i = 0; i < dead.Count; i++)
        {
            Handle handle = dead[i];
            _broker.InvalidateAll(handle);
            _shadowSlot.Invalidate(handle);
        }
    }

    private static bool IsDestroyed(Object target) => target == null;
}

internal sealed class ShadowSlotBroker : IShadowSlot, LeaseBroker.ILeaseChannel<Handle, float>
{
    private sealed class ActiveState
    {
        internal Dictionary<long, (float Cap, LeaseToken Token)>? Caps;
        internal float Authored;
        internal float Written;
        internal long Generation;
        internal bool Active;
    }

    private readonly object _gate = new();
    private readonly Dictionary<Handle, ActiveState> _slots = [];
    private Func<Handle, bool>? _isHandleLive;
    private Action<Handle>? _invalidateSlot;
    private Action? _onLeaseReleased;
    private long _nextGeneration;

    internal int SlotCount
    {
        get
        {
            lock (_gate)
            {
                return _slots.Count;
            }
        }
    }

    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                int count = 0;
                foreach (ActiveState state in _slots.Values)
                {
                    if (state.Caps is { Count: > 0 } caps)
                    {
                        count += caps.Count;
                    }
                }

                return count;
            }
        }
    }

    internal void AttachHandleValidator(Func<Handle, bool> validator) => _isHandleLive = validator;

    internal void AttachInvalidator(Action<Handle> invalidateSlot) =>
        _invalidateSlot = invalidateSlot;

    internal void AttachQuiescentHook(Action onLeaseReleased) => _onLeaseReleased = onLeaseReleased;

    public PortResult<ILease?> TryAcquire(Handle key, float request, LeaseBroker.ScopedBroker owner)
    {
        if (!float.IsFinite(request) || request < 0f)
        {
            return new(PortStatus.Invalid, null);
        }

        if (key.Slot <= 0 || (_isHandleLive is not null && !_isHandleLive(key)))
        {
            Invalidate(key);
            return new(PortStatus.Stale, null);
        }

        lock (_gate)
        {
            if (!_slots.TryGetValue(key, out ActiveState? state))
            {
                state = new ActiveState();
                _slots.Add(key, state);
            }

            long generation = ++_nextGeneration;
            var token = new LeaseToken(
                generation,
                released =>
                {
                    ReleaseCap(key, generation, released);
                    owner.Untrack(released);
                    _onLeaseReleased?.Invoke();
                }
            );
            (state.Caps ??= []).Add(generation, (request, token));
            owner.Track(token);
            return new(PortStatus.Ready, token);
        }
    }

    public ShadowGrant Begin(Handle target, float authored, float cap)
    {
        if (
            target.Slot <= 0
            || !float.IsFinite(authored)
            || !float.IsFinite(cap)
            || authored < 0f
            || cap < 0f
        )
        {
            return default;
        }

        if (_isHandleLive is not null && !_isHandleLive(target))
        {
            Invalidate(target);
            return default;
        }

        lock (_gate)
        {
            if (!_slots.TryGetValue(target, out ActiveState? state))
            {
                state = new ActiveState();
                _slots.Add(target, state);
            }

            if (state.Active)
            {
                return default;
            }

            float effective = MathF.Min(authored, cap);
            if (state.Caps is { Count: > 0 } caps)
            {
                foreach (var entry in caps.Values)
                {
                    if (entry.Token.IsCurrent)
                    {
                        effective = MathF.Min(effective, entry.Cap);
                    }
                }
            }

            state.Authored = authored;
            state.Written = effective;
            state.Generation = ++_nextGeneration;
            state.Active = true;
            return new ShadowGrant(true, effective, state.Generation);
        }
    }

    public ShadowRestore End(Handle target, long generation, float current)
    {
        bool takeover = false;
        ShadowRestore result = default;
        lock (_gate)
        {
            if (
                !_slots.TryGetValue(target, out ActiveState? state)
                || !state.Active
                || state.Generation != generation
            )
            {
                return default;
            }

            state.Active = false;
            if (current.Equals(state.Written))
            {
                result = new ShadowRestore(true, state.Authored);
            }
            else
            {
                takeover = true;
            }
        }

        if (takeover)
        {
            if (_invalidateSlot is not null)
            {
                _invalidateSlot(target);
            }
            else
            {
                Invalidate(target);
            }
        }

        return result;
    }

    public void Invalidate(Handle target)
    {
        LeaseToken[]? tokens = null;
        lock (_gate)
        {
            if (_slots.Remove(target, out ActiveState? state) && state.Caps is { Count: > 0 } caps)
            {
                tokens = new LeaseToken[caps.Count];
                int index = 0;
                foreach (var entry in caps.Values)
                {
                    tokens[index++] = entry.Token;
                }

                caps.Clear();
                state.Caps = null;
            }
        }

        if (tokens is not null)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                tokens[i].Dispose();
            }
        }
    }

    private void ReleaseCap(Handle target, long generation, LeaseToken token)
    {
        lock (_gate)
        {
            if (
                _slots.TryGetValue(target, out ActiveState? state)
                && state.Caps is { } caps
                && caps.TryGetValue(generation, out var entry)
                && ReferenceEquals(entry.Token, token)
            )
            {
                caps.Remove(generation);
                if (caps.Count == 0)
                {
                    state.Caps = null;
                }
            }
        }
    }
}
