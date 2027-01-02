using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SupplierSpec(TextRef Title, IReadOnlyList<NamespacedId> Products)
{
    public TextRef Title { get; } = Title;
    public IReadOnlyList<NamespacedId> Products { get; } = SnapshotList.Copy(Products);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Purchase(
    NamespacedId Supplier,
    IReadOnlyList<Item> Lines,
    int TotalYen
)
{
    public NamespacedId Supplier { get; } = Supplier;
    public IReadOnlyList<Item> Lines { get; } = SnapshotList.Copy(Lines);
    public int TotalYen { get; } = TotalYen;
}

/// <summary>
/// Immutable shopping cart entry inside a <see cref="CartSnapshot"/> (B11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CartLine(
    NamespacedId Distributor,
    NamespacedId Product,
    int Boxes,
    int UnitPriceYen
)
{
    public NamespacedId Distributor { get; } = Distributor;
    public NamespacedId Product { get; } = Product;
    public int Boxes { get; } = Boxes;
    public int UnitPriceYen { get; } = UnitPriceYen;
}

/// <summary>
/// Revisioned snapshot of the player's wholesale order cart (B11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CartSnapshot(
    long Revision,
    IReadOnlyList<CartLine> Lines,
    int TotalYen
)
{
    public long Revision { get; } = Revision;
    public IReadOnlyList<CartLine> Lines { get; } = SnapshotList.Copy(Lines);
    public int TotalYen { get; } = TotalYen;
}

/// <summary>
/// Command payload setting the requested box quantity for a distributor product in the cart (B11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CartEdit(NamespacedId Distributor, NamespacedId Product, int Boxes)
{
    public NamespacedId Distributor { get; } = Distributor;
    public NamespacedId Product { get; } = Product;
    public int Boxes { get; } = Boxes;
}

/// <summary>
/// Offer validation context spanning goods cart edits, furniture buys, and capsule carton orders (B11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct OfferRequest(
    NamespacedId Distributor,
    NamespacedId Product,
    int EffectiveDay,
    int RequestedQuantity,
    int BoxMultiple,
    int CurrentStock,
    NamespacedId Channel
)
{
    public NamespacedId Distributor { get; } = Distributor;
    public NamespacedId Product { get; } = Product;
    public int EffectiveDay { get; } = EffectiveDay;
    public int RequestedQuantity { get; } = RequestedQuantity;
    public int BoxMultiple { get; } = BoxMultiple;
    public int CurrentStock { get; } = CurrentStock;
    public NamespacedId Channel { get; } = Channel;
}

/// <summary>
/// Validation decision returned by <see cref="IOrders.Validate"/> with an optional localized denial reason (B11).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct OfferVerdict(bool Allowed, TextRef Reason)
{
    public bool Allowed { get; } = Allowed;
    public TextRef Reason { get; } = Reason;
}

/// <summary>
/// Registers wholesale suppliers, manages cart reads/edits, validates purchase offers, and observes deliveries.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>OrderModel.SetCartQty</c>,
/// <c>OrderBook.Validate</c>, <c>FurnitureShop.BuyNow</c>, <c>GachaSystem.Order</c>, and
/// <c>OrderModel.HeatLockedReason</c> for release-day gating and bulk reorder apps.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.OrdersAdapter</c>. Projects distributor, product,
/// effective day, requested quantity, box multiple, and current stock into <see cref="Validate"/>
/// uniformly across list, detail, cart, <c>Validate</c>, <c>BuyNow</c>, and capsule orders; applies
/// <c>SetCartQty</c> only after validation succeeds; eliminates temporary global heat/asked state;
/// and clears request context in <c>finally</c> blocks.</para>
/// </remarks>
public interface IOrders
{
    /// <summary>Registry of wholesale supplier definitions.</summary>
    IContentRegistry<SupplierSpec> Suppliers { get; }

    /// <summary>Submits a completed wholesale purchase order.</summary>
    ICommand<Purchase> Place { get; }

    /// <summary>Decorates delivery lead time for a wholesale purchase.</summary>
    IDecorators<Purchase, int> Delivery { get; }

    /// <summary>Emitted when a wholesale order delivery arrives.</summary>
    IEventSource<Change> Delivered { get; }

    /// <summary>Queries the current immutable wholesale cart snapshot (B11).</summary>
    IQuery<WorldKey, CartSnapshot> Cart { get; }

    /// <summary>Edits a line quantity in the wholesale cart after validation (B11).</summary>
    ICommand<CartEdit> Edit { get; }

    /// <summary>Decorates offer purchase eligibility and localized lock reasons across order flows (B11).</summary>
    IDecorators<OfferRequest, OfferVerdict> Validate { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct DrinkSpec(TextRef Title, Asset Art, int PriceYen)
{
    public TextRef Title { get; } = Title;
    public Asset Art { get; } = Art;
    public int PriceYen { get; } = PriceYen;
}

/// <summary>
/// Registers vending machine beverages, queries machine stock, and observes dispense lifecycle events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom vending drinks and observes dispensing without patching
/// vending controller internals.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.VendingAdapter</c>. Projects frozen drink specifications
/// once at attach and validates machine handle generations before serving queries.</para>
/// </remarks>
public interface IVending
{
    /// <summary>Registry of vending drink definitions.</summary>
    IContentRegistry<DrinkSpec> Drinks { get; }

    /// <summary>Queries current stock inside a vending machine handle.</summary>
    IQuery<Handle, IReadOnlyList<Item>> Contents { get; }

    /// <summary>Cancellable event emitted before a drink dispenses.</summary>
    IEventSource<Intent> Dispensing { get; }

    /// <summary>Emitted after a drink dispenses.</summary>
    IEventSource<Change> Dispensed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct UpgradeSpec(
    TextRef Name,
    int CostYen,
    IReadOnlyList<NamespacedId> Requires
)
{
    public TextRef Name { get; } = Name;
    public int CostYen { get; } = CostYen;
    public IReadOnlyList<NamespacedId> Requires { get; } = SnapshotList.Copy(Requires);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct GateInput(NamespacedId Upgrade, int Level, long BalanceYen)
{
    public NamespacedId Upgrade { get; } = Upgrade;
    public int Level { get; } = Level;
    public long BalanceYen { get; } = BalanceYen;
}

/// <summary>
/// Registers shop expansion upgrades, queries owned upgrades, and decorates unlock eligibility gates.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom progression upgrades and unlock conditions without
/// patching expansion purchase dialogs.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ExpansionAdapter</c>. Evaluates <see cref="Allowed"/>
/// before committing upgrades and emits <see cref="Applied"/> after floor topology updates settle.</para>
/// </remarks>
public interface IExpansion
{
    /// <summary>Registry of shop upgrade specifications.</summary>
    IContentRegistry<UpgradeSpec> Upgrades { get; }

    /// <summary>Queries owned shop upgrade IDs in the current world.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Owned { get; }

    /// <summary>Decorates whether an upgrade purchase is permitted.</summary>
    IDecorators<GateInput, bool> Allowed { get; }

    /// <summary>Emitted after an expansion upgrade applies.</summary>
    IEventSource<Change> Applied { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RatingInput(int Visits, int Sales, float Appeal, float Baseline)
{
    public int Visits { get; } = Visits;
    public int Sales { get; } = Sales;
    public float Appeal { get; } = Appeal;
    public float Baseline { get; } = Baseline;
}

/// <summary>
/// Queries shop reputation rating, decorates daily reputation scoring, and observes review updates.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adjusts reputation math or reacts to customer reviews without
/// direct reflection into shop score fields.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ReputationAdapter</c>. Clamps decorated scores within
/// valid host rating bounds and publishes immutable review change notifications.</para>
/// </remarks>
public interface IReputation
{
    /// <summary>Queries the current shop reputation rating.</summary>
    IQuery<WorldKey, float> Rating { get; }

    /// <summary>Decorates daily reputation score computation.</summary>
    IDecorators<RatingInput, float> Score { get; }

    /// <summary>Emitted after shop reputation is reviewed.</summary>
    IEventSource<Change> Reviewed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SimulationView(int Day, int Visitors, int Inventory)
{
    public int Day { get; } = Day;
    public int Visitors { get; } = Visitors;
    public int Inventory { get; } = Inventory;
}

/// <summary>
/// Queries high-level shop simulation snapshots and decorates visitor forecast calculations.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adjusts visitor traffic forecasts and reads world simulation
/// baselines cleanly without scraping private simulation managers.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SimulationAdapter</c>. Reads immutable daily snapshots
/// and applies bounded non-negative forecast decorators once per planning step.</para>
/// </remarks>
public interface ISimulation
{
    /// <summary>Queries the current day, visitor count, and inventory count snapshot.</summary>
    IQuery<WorldKey, SimulationView> Snapshot { get; }

    /// <summary>Decorates projected customer traffic forecast.</summary>
    IDecorators<SimulationView, int> Forecast { get; }
}
