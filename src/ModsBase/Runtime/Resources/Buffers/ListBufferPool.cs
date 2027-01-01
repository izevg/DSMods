using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DojinshiShop.ModsBase.Runtime.Resources.Buffers;

internal sealed class ListBufferPool<T>
{
    private const int MaxRetainedLists = 4;
    private const int MaxRetainedCapacity = 256;
    private readonly Stack<List<T>> _available = new(MaxRetainedLists);

    internal List<T> Rent() => _available.TryPop(out List<T> list) ? list : [];

    internal void Return(List<T> list)
    {
        list.Clear();
        if (_available.Count < MaxRetainedLists && list.Capacity <= MaxRetainedCapacity)
        {
            _available.Push(list);
        }
    }
}

// A reused list is wrapped by a fresh lease. Disposing an old lease cannot release a later rent.
public sealed class BufferLease<T> : IDisposable
{
    private readonly ListBufferPool<T> _pool;
    private List<T>? _items;

    internal BufferLease(ListBufferPool<T> pool)
    {
        _pool = pool;
        _items = pool.Rent();
    }

    [SuppressMessage(
        "Design",
        "CA1002",
        Justification = "Unity component searches fill a caller-owned concrete List."
    )]
    public List<T> Items => _items ?? throw new ObjectDisposedException(nameof(BufferLease<T>));

    public void Dispose()
    {
        if (_items is { } items)
        {
            _items = null;
            _pool.Return(items);
        }
    }
}
