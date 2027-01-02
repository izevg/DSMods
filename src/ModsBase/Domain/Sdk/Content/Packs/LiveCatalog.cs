using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

/// <summary>
/// Command payload publishing an owner-scoped live catalog overlay of upserts and tombstoned withdrawals (C09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CatalogChangeSet(
    NamespacedId Owner,
    long BaseRevision,
    IReadOnlyList<NamespacedId> Upserts,
    IReadOnlyList<NamespacedId> Withdrawals,
    bool InvalidateCaches
)
{
    public NamespacedId Owner { get; } = Owner;
    public long BaseRevision { get; } = BaseRevision;
    public IReadOnlyList<NamespacedId> Upserts { get; } = SnapshotList.Copy(Upserts);
    public IReadOnlyList<NamespacedId> Withdrawals { get; } = SnapshotList.Copy(Withdrawals);
    public bool InvalidateCaches { get; } = InvalidateCaches;
}

/// <summary>
/// Immutable notification emitted after a live catalog overlay commits and invalidates native caches (C09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CatalogDelta(
    NamespacedId Owner,
    long Revision,
    int UpsertCount,
    int TombstoneCount
)
{
    public NamespacedId Owner { get; } = Owner;
    public long Revision { get; } = Revision;
    public int UpsertCount { get; } = UpsertCount;
    public int TombstoneCount { get; } = TombstoneCount;
}

/// <summary>
/// Immutable revision status for an entry tracked by <see cref="ILiveCatalog.Current"/> (C09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CatalogRevision(NamespacedId EntryId, long Revision, bool Tombstoned)
{
    public NamespacedId EntryId { get; } = EntryId;
    public long Revision { get; } = Revision;
    public bool Tombstoned { get; } = Tombstoned;
}

/// <summary>
/// Publishes per-save product overlays, in-place edits, tombstoned withdrawals, and cache invalidations (C09).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces deep inheritance-chain field copying, inactive
/// <c>Product</c> scans, and manual eviction of private caches (<c>DepthHub.pictures</c>,
/// <c>MockProducts.texCache</c>, <c>ShopWorld.data</c>/<c>packData</c>, <c>GachaToys.texMats</c>,
/// <c>StorageLabels.cards</c>, <c>OrderModel.offers</c>/<c>rev</c>, <c>DepthModels.cache</c>,
/// <c>InteriorWorld.loaded</c>, <c>TcgDuelCards.cache</c>, <c>TcgSet.byId</c>, and
/// <c>BookPrinter.samples</c>).</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.LiveCatalogAdapter</c>. Builds an immutable overlay per
/// owner without ever unfreezing startup <c>RegistryHub</c> tables; merges by revision; executes
/// compiled type-specific copy and cache-eviction plans; updates only indexed affected handles from
/// <see cref="World.IEntityIndex"/>; signals stock, LOD, collider, and UI invalidation before
/// retiring old assets; and preserves tombstones for saved item references.</para>
/// </remarks>
public interface ILiveCatalog
{
    /// <summary>Publishes an atomic owner-scoped catalog upsert/withdrawal changeset (C09).</summary>
    ICommand<CatalogChangeSet> Publish { get; }

    /// <summary>Emitted after a catalog changeset applies and dependent caches invalidate (C09).</summary>
    IEventSource<CatalogDelta> Applied { get; }

    /// <summary>Queries the active overlay revision and tombstone state of a catalog entry (C09).</summary>
    IQuery<NamespacedId, CatalogRevision> Current { get; }
}
