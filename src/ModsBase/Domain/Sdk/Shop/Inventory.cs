using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SlotView(
    Revision Shelf,
    NamespacedId Facing,
    int Capacity,
    IReadOnlyList<Item> Contents
)
{
    public Revision Shelf { get; } = Shelf;
    public NamespacedId Facing { get; } = Facing;
    public int Capacity { get; } = Capacity;
    public IReadOnlyList<Item> Contents { get; } = SnapshotList.Copy(Contents);
}

/// <summary>
/// Registered shelf restocking mode option projected into staff management UI (B08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RowMode(TextRef Label, int Order)
{
    public TextRef Label { get; } = Label;
    public int Order { get; } = Order;
}

/// <summary>
/// Command payload switching the active restock row mode on a shelf or shop policy (B08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SetMode(Handle Shelf, NamespacedId Mode)
{
    public Handle Shelf { get; } = Shelf;
    public NamespacedId Mode { get; } = Mode;
}

/// <summary>
/// Immutable row eligibility context shared across shelf placement and restock planning (B08, B09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RowCandidate(
    Revision Shelf,
    NamespacedId Mode,
    NamespacedId Product,
    NamespacedId? LockedProduct,
    GoodsFormat Format,
    int Rating,
    IReadOnlyList<NamespacedId> Tags,
    NamespacedId Facing,
    int Capacity,
    int Occupied,
    bool Busy
)
{
    public Revision Shelf { get; } = Shelf;
    public NamespacedId Mode { get; } = Mode;
    public NamespacedId Product { get; } = Product;
    public NamespacedId? LockedProduct { get; } = LockedProduct;
    public GoodsFormat Format { get; } = Format;
    public int Rating { get; } = Rating;
    public IReadOnlyList<NamespacedId> Tags { get; } = SnapshotList.Copy(Tags);
    public NamespacedId Facing { get; } = Facing;
    public int Capacity { get; } = Capacity;
    public int Occupied { get; } = Occupied;
    public bool Busy { get; } = Busy;
}

/// <summary>
/// Queries shelf slots, registers restock row modes, arbitrates row acceptance, and emits placement events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>DepthModels.SetShelfMode</c>,
/// <c>get_ShelfMode</c>/<c>get_ShelfModes</c>, <c>DepthGame.RowTakes</c>, and cross-plugin
/// reflection patching another mod's <c>RowAllowed</c> helper.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ShelfAdapter</c>. Maps <c>DepthModels.d</c>,
/// <c>restockRows</c>, locked product ID, format, tags, rating, facing, capacity, and busy flags
/// via compiled publicized accessors; projects <see cref="Modes"/> labels into staff UI; intersects
/// all <see cref="Accept"/> denials before planning and again at placement; and eliminates cross-mod
/// assembly scanning by composing every policy in one pipeline.</para>
/// </remarks>
public interface IShelves
{
    /// <summary>Queries the contents and capacity of a shelf slot handle.</summary>
    IQuery<Handle, SlotView> Slot { get; }

    /// <summary>Decorates item placement pose within a shelf slot.</summary>
    IDecorators<SlotView, Pose> Place { get; }

    /// <summary>Cancellable event emitted before an item is placed onto a shelf.</summary>
    IEventSource<Intent> Placing { get; }

    /// <summary>Emitted after shelf contents or mode change.</summary>
    IEventSource<Change> Changed { get; }

    /// <summary>Registry of selectable shelf restock row modes (B08).</summary>
    IContentRegistry<RowMode> Modes { get; }

    /// <summary>Selects the active shelf restock row mode (B08).</summary>
    ICommand<SetMode> Select { get; }

    /// <summary>Decorates shelf row eligibility before planning and at placement (B08).</summary>
    IDecorators<RowCandidate, bool> Accept { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct StockMove(Revision From, Revision To, Item Goods)
{
    public Revision From { get; } = From;
    public Revision To { get; } = To;
    public Item Goods { get; } = Goods;
}

/// <summary>
/// Immutable snapshot of a stored stock box and its rack ownership and availability flags (B07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StockEntry(
    Handle Box,
    Handle Rack,
    NamespacedId Product,
    int Count,
    bool Busy,
    bool Excluded
)
{
    public Handle Box { get; } = Box;
    public Handle Rack { get; } = Rack;
    public NamespacedId Product { get; } = Product;
    public int Count { get; } = Count;
    public bool Busy { get; } = Busy;
    public bool Excluded { get; } = Excluded;
}

/// <summary>
/// Context passed to <see cref="IStorage.Source"/> when selecting a source box for a product (B07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SourceQuery(
    Revision Revision,
    NamespacedId Product,
    IReadOnlyList<StockEntry> Candidates
)
{
    public Revision Revision { get; } = Revision;
    public NamespacedId Product { get; } = Product;
    public IReadOnlyList<StockEntry> Candidates { get; } = SnapshotList.Copy(Candidates);
}

/// <summary>
/// Selected source box decision returned by <see cref="IStorage.Source"/> (B07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SourceChoice(Handle SelectedBox, bool Found)
{
    public Handle SelectedBox { get; } = SelectedBox;
    public bool Found { get; } = Found;
}

/// <summary>
/// Revisioned immutable snapshot of aggregated storage ledger entries (B07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StockSnapshot(Revision Revision, IReadOnlyList<StockEntry> Entries)
{
    public Revision Revision { get; } = Revision;
    public IReadOnlyList<StockEntry> Entries { get; } = SnapshotList.Copy(Entries);
}

/// <summary>
/// Queries storage racks and aggregated stock lines, moves stock, and decorates source-box selection.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>StorageSystem.Describe</c>,
/// <c>StockLedger.Lines</c>, <c>StockLedger.Draws</c>, and both <c>StockLedger.Source</c> overloads
/// for rack-aware filtering and multi-trip restocking.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StorageAdapter</c>. Indexes <c>StoredBox</c> handles by
/// rack when <c>Describe</c> returns; snapshots product, source, count, rack, and busy/excluded flags
/// immutably; applies one shared eligibility policy across <c>Lines</c>, <c>Draws</c>, and both
/// <c>Source</c> overloads; and never exposes pooled native lists or raw predicates.</para>
/// </remarks>
public interface IStorage
{
    /// <summary>Queries the items stored in a specific rack handle.</summary>
    IQuery<Handle, IReadOnlyList<Item>> Rack { get; }

    /// <summary>Queries total available stock quantity for a product ID.</summary>
    IQuery<NamespacedId, int> Available { get; }

    /// <summary>Submits a stock transfer between storage revisions.</summary>
    ICommand<StockMove> Move { get; }

    /// <summary>Emitted when storage rack inventory changes.</summary>
    IEventSource<Change> Changed { get; }

    /// <summary>Decorates source storage box selection for restock or draw queries (B07).</summary>
    IDecorators<SourceQuery, SourceChoice> Source { get; }

    /// <summary>Queries an immutable revisioned snapshot of all indexed stock entries (B07).</summary>
    IQuery<Revision, StockSnapshot> Lines { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RestockInput(
    Revision Source,
    Revision Target,
    Item Requested,
    int Available
)
{
    public Revision Source { get; } = Source;
    public Revision Target { get; } = Target;
    public Item Requested { get; } = Requested;
    public int Available { get; } = Available;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RestockPlan(int Quantity, int Priority, NamespacedId Route)
{
    public int Quantity { get; } = Quantity;
    public int Priority { get; } = Priority;
    public NamespacedId Route { get; } = Route;
}

/// <summary>
/// Immutable planned restock task entry inside a <see cref="TaskBatch"/> (B09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RestockTaskView(
    NamespacedId TaskId,
    Revision Source,
    Revision Target,
    Item Goods,
    int Priority,
    int Room
)
{
    public NamespacedId TaskId { get; } = TaskId;
    public Revision Source { get; } = Source;
    public Revision Target { get; } = Target;
    public Item Goods { get; } = Goods;
    public int Priority { get; } = Priority;
    public int Room { get; } = Room;
}

/// <summary>
/// Batch planning input passed to <see cref="IRestock.PlanMany"/> (B09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PlanBatch(
    Revision StockRevision,
    int MaxTasks,
    IReadOnlyList<RowCandidate> Rows,
    IReadOnlyList<NamespacedId> ExcludedProducts
)
{
    public Revision StockRevision { get; } = StockRevision;
    public int MaxTasks { get; } = MaxTasks;
    public IReadOnlyList<RowCandidate> Rows { get; } = SnapshotList.Copy(Rows);
    public IReadOnlyList<NamespacedId> ExcludedProducts { get; } =
        SnapshotList.Copy(ExcludedProducts);
}

/// <summary>
/// Immutable batch of planned restock tasks returned by <see cref="IRestock.PlanMany"/> (B09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TaskBatch(IReadOnlyList<RestockTaskView> Tasks)
{
    public IReadOnlyList<RestockTaskView> Tasks { get; } = SnapshotList.Copy(Tasks);
}

/// <summary>
/// Reconciled task, source box, and target slot selection decorated by <see cref="IRestock.Select"/> (B09).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TaskChoice(
    NamespacedId TaskId,
    Handle SourceBox,
    Handle TargetSlot,
    bool Accepted
)
{
    public NamespacedId TaskId { get; } = TaskId;
    public Handle SourceBox { get; } = SourceBox;
    public Handle TargetSlot { get; } = TargetSlot;
    public bool Accepted { get; } = Accepted;
}

/// <summary>
/// Decorates single and multi-task restock planning and task selection, and emits restock lifecycle events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces competing Harmony patches on <c>RestockPlanner.Plan</c>
/// (10-parameter overload) and <c>DepthGame.NextRestock</c> (6-parameter overload) for locked-row
/// prioritization, multi-trip grouping, and shelf behavior filters.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.RestockAdapter</c>. Snapshots <c>Plan(10)</c> rows, stock
/// revision, task limits, exclusions, and item metadata into <see cref="PlanBatch"/>; sorts, filters,
/// and groups tasks cleanly; reconciles task ID, source box, and target slot atomically on
/// <c>NextRestock(6)</c> via <see cref="Select"/>; rejects stale assignments after busy/zone/room
/// validation; and returns immutable batches instead of borrowed pooled lists.</para>
/// </remarks>
public interface IRestock
{
    /// <summary>Decorates a single restock quantity, priority, and route decision.</summary>
    IDecorators<RestockInput, RestockPlan> Plan { get; }

    /// <summary>Emitted when a restock task is assigned to a staff member.</summary>
    IEventSource<Change> Assigned { get; }

    /// <summary>Emitted when a restock task completes.</summary>
    IEventSource<Change> Completed { get; }

    /// <summary>Decorates batch restock candidate filtering, ordering, and grouping (B09).</summary>
    IDecorators<PlanBatch, TaskBatch> PlanMany { get; }

    /// <summary>Decorates final task, source box, and target slot reconciliation (B09).</summary>
    IDecorators<TaskChoice, TaskChoice> Select { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct BoxView(NamespacedId Size, Area Inside, IReadOnlyList<Item> Items)
{
    public NamespacedId Size { get; } = Size;
    public Area Inside { get; } = Inside;
    public IReadOnlyList<Item> Items { get; } = SnapshotList.Copy(Items);
}

/// <summary>
/// Queries stock box geometry, decorates box packing layouts, and leases box cover art.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Customizes stock box packing poses and cover visuals without
/// patching <c>StockBatcher</c> or <c>StockBox</c> rendering directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StockPresentationAdapter</c>. Emits revisioned
/// invalidation events before mesh rebuilds and releases leased covers cleanly on box pool recycle.</para>
/// </remarks>
public interface IStockPresentation
{
    /// <summary>Queries the interior geometry and contents of a stock box handle.</summary>
    IQuery<Handle, BoxView> Box { get; }

    /// <summary>Decorates item packing poses inside a stock box.</summary>
    IDecorators<BoxView, IReadOnlyList<Pose>> Pack { get; }

    /// <summary>Emitted when cached stock box visuals invalidate.</summary>
    IEventSource<Change> Invalidated { get; }

    /// <summary>Leases a reversible cover asset override for a stock box handle.</summary>
    ILeaseBroker<Handle, Asset> Cover { get; }
}
