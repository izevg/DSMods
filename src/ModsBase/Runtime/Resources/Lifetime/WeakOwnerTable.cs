using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DojinshiShop.ModsBase.Runtime.Resources.Lifetime;

public sealed class WeakOwnerTable<TOwner, TState>(Func<TOwner, bool> isLive)
    where TOwner : class
    where TState : class
{
    private readonly ConditionalWeakTable<TOwner, Entry> _table = new();
    private readonly List<WeakReference<TOwner>> _tracked = [];

    public void Add(TOwner owner, long epoch, TState state)
    {
        if (!isLive(owner))
        {
            throw new ArgumentException("The owner is not live.", nameof(owner));
        }

        _table.Add(owner, new Entry(epoch, state));
        _tracked.Add(new WeakReference<TOwner>(owner));
    }

    public bool TryGet(TOwner owner, long epoch, out TState? state)
    {
        state = null;
        if (!isLive(owner))
        {
            return false;
        }

        if (!_table.TryGetValue(owner, out Entry entry) || entry.Epoch != epoch)
        {
            return false;
        }

        state = entry.State;
        return true;
    }

    public bool Evict(TOwner owner)
    {
        bool removed = _table.Remove(owner);
        _tracked.RemoveAll(reference =>
            !reference.TryGetTarget(out TOwner target) || ReferenceEquals(target, owner)
        );
        return removed;
    }

    public void Sweep(Action<TState> evict)
    {
        for (int index = _tracked.Count - 1; index >= 0; index--)
        {
            if (!_tracked[index].TryGetTarget(out TOwner owner))
            {
                _tracked.RemoveAt(index);
            }
            else if (!isLive(owner) && _table.TryGetValue(owner, out Entry entry))
            {
                _tracked.RemoveAt(index);
                _table.Remove(owner);
                evict(entry.State);
            }
        }
    }

    public void Drain(Action<TState> evict)
    {
        KeyValuePair<TOwner, Entry>[] entries = System.Linq.Enumerable.ToArray(_table);
        _table.Clear();
        _tracked.Clear();
        using var scope = new Scopes.TeardownScope();
        foreach (KeyValuePair<TOwner, Entry> entry in entries)
        {
            TState state = entry.Value.State;
            scope.Register(() => evict(state));
        }
    }

    private sealed record Entry(long Epoch, TState State);
}
