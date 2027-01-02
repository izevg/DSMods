using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

internal sealed class RegistryHub
{
    private readonly object _gate = new();
    private readonly Dictionary<
        NamespacedId,
        (Type EntryType, object Snapshot, string Owner)
    > _published = [];

    internal RegistryTransaction CreateTransaction(
        string ownerModId,
        TeardownScope scope,
        Func<bool> isOpen
    ) => new(this, ownerModId, scope, isOpen);

    private FrozenRegistry<TEntry> ReadPublished<TEntry>(NamespacedId catalogId)
    {
        lock (_gate)
        {
            if (!_published.TryGetValue(catalogId, out var existing))
            {
                return FrozenRegistry<TEntry>.Empty;
            }

            if (existing.EntryType != typeof(TEntry))
            {
                throw new InvalidOperationException(
                    $"Catalog '{catalogId}' stores '{existing.EntryType.Name}', not '{typeof(TEntry).Name}'."
                );
            }

            return (FrozenRegistry<TEntry>)existing.Snapshot;
        }
    }

    private void Publish(
        string ownerModId,
        IReadOnlyList<(NamespacedId Id, Type EntryType, object Snapshot)> frozen,
        TeardownScope scope
    )
    {
        lock (_gate)
        {
            for (int i = 0; i < frozen.Count; i++)
            {
                if (_published.ContainsKey(frozen[i].Id))
                {
                    throw new InvalidOperationException(
                        $"Catalog '{frozen[i].Id}' is already published."
                    );
                }
            }

            for (int i = 0; i < frozen.Count; i++)
            {
                var item = frozen[i];
                _published.Add(item.Id, (item.EntryType, item.Snapshot, ownerModId));
                scope.Register(() => Remove(item.Id, item.Snapshot));
            }
        }
    }

    private void Remove(NamespacedId catalogId, object expected)
    {
        lock (_gate)
        {
            if (
                _published.TryGetValue(catalogId, out var existing)
                && ReferenceEquals(existing.Snapshot, expected)
            )
            {
                _published.Remove(catalogId);
            }
        }

        if (expected is IStaleableRegistry staleable)
        {
            staleable.MarkStale();
        }
    }

    internal sealed class RegistryTransaction : IRegistryHub
    {
        private readonly RegistryHub _hub;
        private readonly string _ownerModId;
        private readonly TeardownScope _scope;
        private readonly Func<bool> _isOpen;
        private readonly Dictionary<NamespacedId, IFreezableCatalog> _staged = [];
        private readonly ConcurrentDictionary<
            NamespacedId,
            (object Snapshot, object View)
        > _readCache = new();
        private List<(NamespacedId Id, Type EntryType, object Snapshot)>? _frozen;
        private bool _sealed;

        internal RegistryTransaction(
            RegistryHub hub,
            string ownerModId,
            TeardownScope scope,
            Func<bool> isOpen
        )
        {
            _hub = hub;
            _ownerModId = ownerModId;
            _scope = scope;
            _isOpen = isOpen;
            _scope.Register(MarkAllStale);
        }

        public IContentRegistry<TEntry> Define<TEntry>(RegistryKey<TEntry> catalog)
        {
            if (!_isOpen())
            {
                throw new ObjectDisposedException(nameof(IRegistryHub));
            }

            if (_sealed)
            {
                throw new InvalidOperationException(
                    $"Registry transaction for '{_ownerModId}' is already frozen."
                );
            }

            if (catalog.Id.IsDefault)
            {
                throw new ArgumentException("Catalog id cannot be default.", nameof(catalog));
            }

            if (!string.Equals(catalog.Id.ModId, _ownerModId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Owner '{_ownerModId}' cannot define catalog '{catalog.Id}'."
                );
            }

            if (_staged.ContainsKey(catalog.Id))
            {
                throw new InvalidOperationException(
                    $"Catalog '{catalog.Id}' was already defined in this transaction."
                );
            }

            var created = new ContentRegistry<TEntry>(catalog.Id, _ownerModId);
            _staged.Add(catalog.Id, created);
            return created;
        }

        public IRegistry<NamespacedId, TEntry> Read<TEntry>(RegistryKey<TEntry> catalog)
        {
            if (!_isOpen())
            {
                throw new ObjectDisposedException(nameof(IRegistryHub));
            }

            FrozenRegistry<TEntry> snapshot = ResolveSnapshot<TEntry>(catalog.Id);
            if (
                _readCache.TryGetValue(catalog.Id, out var cached)
                && ReferenceEquals(cached.Snapshot, snapshot)
            )
            {
                return (IRegistry<NamespacedId, TEntry>)cached.View;
            }

            var view = new ScopedFrozenRegistry<TEntry>(snapshot, _isOpen);
            _readCache[catalog.Id] = (snapshot, view);
            return view;
        }

        private FrozenRegistry<TEntry> ResolveSnapshot<TEntry>(NamespacedId catalogId)
        {
            if (_frozen is not null)
            {
                for (int i = 0; i < _frozen.Count; i++)
                {
                    if (_frozen[i].Id == catalogId)
                    {
                        if (_frozen[i].EntryType != typeof(TEntry))
                        {
                            throw new InvalidOperationException(
                                $"Catalog '{catalogId}' stores '{_frozen[i].EntryType.Name}', not '{typeof(TEntry).Name}'."
                            );
                        }

                        return (FrozenRegistry<TEntry>)_frozen[i].Snapshot;
                    }
                }
            }

            return _hub.ReadPublished<TEntry>(catalogId);
        }

        internal void Freeze()
        {
            if (_sealed)
            {
                return;
            }

            _sealed = true;
            var snapshots = new List<(NamespacedId Id, Type EntryType, object Snapshot)>(
                _staged.Count
            );
            foreach (IFreezableCatalog catalog in _staged.Values)
            {
                snapshots.Add((catalog.CatalogId, catalog.EntryType, catalog.FreezeSnapshot()));
            }

            _frozen = snapshots;
        }

        internal void Publish()
        {
            Freeze();
            if (_frozen is { Count: > 0 })
            {
                _hub.Publish(_ownerModId, _frozen, _scope);
            }
        }

        private void MarkAllStale()
        {
            _readCache.Clear();
            foreach (IFreezableCatalog catalog in _staged.Values)
            {
                catalog.MarkStale();
            }

            if (_frozen is not null)
            {
                for (int i = 0; i < _frozen.Count; i++)
                {
                    if (_frozen[i].Snapshot is IStaleableRegistry staleable)
                    {
                        staleable.MarkStale();
                    }
                }
            }
        }
    }
}
