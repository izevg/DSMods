using System;
using System.Collections.Generic;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

internal interface IStaleableRegistry
{
    void MarkStale();
}

internal sealed class FrozenRegistry<TEntry> : IRegistry<NamespacedId, TEntry>, IStaleableRegistry
{
    internal static FrozenRegistry<TEntry> Empty { get; } =
        new([], Array.Empty<NamespacedId>(), canBeStale: false);

    private readonly Dictionary<NamespacedId, TEntry> _entries;
    private readonly IReadOnlyList<NamespacedId> _ids;
    private readonly bool _canBeStale;
    private readonly bool _copyOnRead;
    private int _stale;

    internal FrozenRegistry(
        Dictionary<NamespacedId, TEntry> entries,
        NamespacedId[] sortedIds,
        bool canBeStale = true
    )
    {
        _entries = entries;
        _ids = FrozenListView<NamespacedId>.Wrap(sortedIds);
        _canBeStale = canBeStale;
        _copyOnRead = RegistryValueSnapshot.RequiresCopyOnRead(entries);
    }

    internal bool IsStale => _canBeStale && Volatile.Read(ref _stale) != 0;

    public int Count => IsStale ? 0 : _entries.Count;

    public bool IsFrozen => !IsStale;

    public IReadOnlyList<NamespacedId> Ids => IsStale ? FrozenListView<NamespacedId>.Empty : _ids;

    public bool TryGet(NamespacedId id, out TEntry entry)
    {
        if (IsStale || !_entries.TryGetValue(id, out TEntry stored))
        {
            entry = default!;
            return false;
        }

        entry = _copyOnRead ? RegistryValueSnapshot.Copy(stored, wrapReadOnly: false) : stored;
        return true;
    }

    public void MarkStale()
    {
        if (_canBeStale)
        {
            Interlocked.Exchange(ref _stale, 1);
        }
    }
}

internal sealed class ScopedFrozenRegistry<TEntry>(FrozenRegistry<TEntry> inner, Func<bool> isOpen)
    : IRegistry<NamespacedId, TEntry>
{
    private bool IsLive => isOpen() && !inner.IsStale;

    public int Count => IsLive ? inner.Count : 0;

    public bool IsFrozen => IsLive && inner.IsFrozen;

    public IReadOnlyList<NamespacedId> Ids =>
        IsLive ? inner.Ids : FrozenListView<NamespacedId>.Empty;

    public bool TryGet(NamespacedId id, out TEntry entry)
    {
        if (!IsLive)
        {
            entry = default!;
            return false;
        }

        return inner.TryGet(id, out entry);
    }
}
