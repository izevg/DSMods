using System;
using System.Collections.Generic;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

internal interface IFreezableCatalog : IStaleableRegistry
{
    NamespacedId CatalogId { get; }
    Type EntryType { get; }
    bool HasConflict { get; }
    object FreezeSnapshot();
}

internal sealed class ContentRegistry<TEntry>(NamespacedId catalogId, string ownerModId)
    : IContentRegistry<TEntry>,
        IFreezableCatalog
{
    private readonly Dictionary<NamespacedId, TEntry> _staging = [];
    private FrozenRegistry<TEntry>? _frozen;
    private int _stale;

    public NamespacedId CatalogId { get; } = catalogId;

    public Type EntryType => typeof(TEntry);

    public bool HasConflict { get; private set; }

    private bool IsStale => Volatile.Read(ref _stale) != 0;

    public int Count => IsStale ? 0 : (_frozen is not null ? _frozen.Count : _staging.Count);

    public bool IsFrozen => !IsStale && _frozen is not null && _frozen.IsFrozen;

    public IReadOnlyList<NamespacedId> Ids
    {
        get
        {
            if (IsStale)
            {
                return FrozenListView<NamespacedId>.Empty;
            }

            if (_frozen is not null)
            {
                return _frozen.Ids;
            }

            var keys = new NamespacedId[_staging.Count];
            _staging.Keys.CopyTo(keys, 0);
            Array.Sort(keys);
            return FrozenListView<NamespacedId>.Wrap(keys);
        }
    }

    public bool TryGet(NamespacedId id, out TEntry entry)
    {
        if (IsStale)
        {
            entry = default!;
            return false;
        }

        if (_frozen is not null)
        {
            return _frozen.TryGet(id, out entry);
        }

        if (!_staging.TryGetValue(id, out TEntry stored))
        {
            entry = default!;
            return false;
        }

        entry = RegistryValueSnapshot.Copy(stored, wrapReadOnly: false);
        return true;
    }

    public PortStatus Register(NamespacedId id, TEntry entry)
    {
        if (IsStale)
        {
            return PortStatus.Stale;
        }

        if (_frozen is not null)
        {
            return PortStatus.WrongPhase;
        }

        if (id.IsDefault || !RegistryValueSnapshot.IsSupported(entry))
        {
            return PortStatus.Invalid;
        }

        if (!string.Equals(id.ModId, ownerModId, StringComparison.Ordinal))
        {
            return PortStatus.Denied;
        }

        if (_staging.ContainsKey(id))
        {
            HasConflict = true;
            return PortStatus.Conflict;
        }

        _staging.Add(id, RegistryValueSnapshot.Copy(entry, wrapReadOnly: true));
        return PortStatus.Ready;
    }

    public object FreezeSnapshot()
    {
        if (_frozen is not null)
        {
            return _frozen;
        }

        if (HasConflict)
        {
            throw new InvalidOperationException(
                $"Catalog '{CatalogId}' cannot freeze because a duplicate registration occurred."
            );
        }

        var copy = new Dictionary<NamespacedId, TEntry>(_staging.Count);
        foreach (KeyValuePair<NamespacedId, TEntry> pair in _staging)
        {
            copy.Add(pair.Key, RegistryValueSnapshot.Copy(pair.Value, wrapReadOnly: true));
        }

        var ids = new NamespacedId[copy.Count];
        copy.Keys.CopyTo(ids, 0);
        Array.Sort(ids);
        _frozen = new FrozenRegistry<TEntry>(copy, ids);
        if (IsStale)
        {
            _frozen.MarkStale();
        }

        return _frozen;
    }

    public void MarkStale()
    {
        Interlocked.Exchange(ref _stale, 1);
        _frozen?.MarkStale();
    }
}
