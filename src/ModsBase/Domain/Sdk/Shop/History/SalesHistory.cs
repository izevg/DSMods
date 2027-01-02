using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

/// <summary>
/// Query range selecting historical sales and inventory records by world, optional product, and day span (C11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SalesRange(
    WorldKey World,
    NamespacedId? Product,
    int StartDay,
    int EndDay
)
{
    public WorldKey World { get; } = World;
    public NamespacedId? Product { get; } = Product;
    public int StartDay { get; } = StartDay;
    public int EndDay { get; } = EndDay;
}

/// <summary>
/// Immutable per-product sale or historical line distinguishing observed facts from reconstructed values (C11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SaleLine(
    int Day,
    NamespacedId Product,
    int Quantity,
    long ProceedsYen,
    long CostYen,
    bool ObservedFact
)
{
    public int Day { get; } = Day;
    public NamespacedId Product { get; } = Product;
    public int Quantity { get; } = Quantity;
    public long ProceedsYen { get; } = ProceedsYen;
    public long CostYen { get; } = CostYen;
    public bool ObservedFact { get; } = ObservedFact;
}

/// <summary>
/// Revisioned immutable sales history snapshot returned by <see cref="ISalesHistory.Read"/> (C11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SalesSnapshot(
    long Revision,
    IReadOnlyList<SaleLine> Lines,
    int ReconstructedInventory
)
{
    public long Revision { get; } = Revision;
    public IReadOnlyList<SaleLine> Lines { get; } = SnapshotList.Copy(Lines);
    public int ReconstructedInventory { get; } = ReconstructedInventory;
}

/// <summary>
/// Queries per-product sales, margins, and stock history and streams live till-sale receipt lines (C11).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>GameState</c> history reconstruction, loose box
/// scans for inventory shortfalls, and direct till-receipt polling for analytics dashboards, reorder
/// calculators, and one-off sale triggers.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.HistoryAdapter</c>. Indexes <c>GameState</c> sales,
/// orders, delivered status, inventory, and wholesale cost once per save generation and updates
/// incrementally on checkout receipts. Exposes dated quantities, proceeds, and costs; explicitly
/// distinguishes reconstructed inventory from observed receipt facts via
/// <see cref="SaleLine.ObservedFact"/>; and streams exact per-product receipts on <see cref="Sold"/>
/// with zero hot-path scene scanning.</para>
/// </remarks>
public interface ISalesHistory
{
    /// <summary>Queries revisioned dated sales, proceeds, and cost lines over a day range (C11).</summary>
    IQuery<SalesRange, SalesSnapshot> Read { get; }

    /// <summary>Emitted with an exact per-product receipt line when a till sale completes (C11).</summary>
    IEventSource<SaleLine> Sold { get; }
}
