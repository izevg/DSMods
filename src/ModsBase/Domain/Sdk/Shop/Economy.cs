using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

[StructLayout(LayoutKind.Auto)]
public readonly record struct DayView(int Day, NamespacedId Phase, float Minutes, bool Open)
{
    public int Day { get; } = Day;
    public NamespacedId Phase { get; } = Phase;
    public float Minutes { get; } = Minutes;
    public bool Open { get; } = Open;
}

/// <summary>
/// Queries the shop's daily schedule phase, decorates day duration, and emits open/close transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>GameState</c> day polling and clock hooks for
/// scheduled events, opening-hour extensions, and daily resets.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ShopCycleAdapter</c>. Emits immutable phase transitions
/// from a single time-of-day gateway with zero per-frame allocations.</para>
/// </remarks>
public interface IShopCycle
{
    /// <summary>Queries the current shop day number, phase, clock minutes, and open state.</summary>
    IQuery<WorldKey, DayView> Day { get; }

    /// <summary>Cancellable event emitted before the shop opens for the day.</summary>
    IEventSource<Intent> Opening { get; }

    /// <summary>Emitted after the shop closes for the day.</summary>
    IEventSource<Change> Closed { get; }

    /// <summary>Decorates effective business-day duration.</summary>
    IDecorators<DayView, float> Duration { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LedgerRow(NamespacedId Category, long AmountYen, int Day)
{
    public NamespacedId Category { get; } = Category;
    public long AmountYen { get; } = AmountYen;
    public int Day { get; } = Day;
}

/// <summary>
/// Command payload requesting an atomic economy debit or credit transfer (B24).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LedgerTransfer(
    NamespacedId TransactionId,
    NamespacedId Category,
    int Day,
    long DeltaYen,
    TextRef Reason
)
{
    public NamespacedId TransactionId { get; } = TransactionId;
    public NamespacedId Category { get; } = Category;
    public int Day { get; } = Day;
    public long DeltaYen { get; } = DeltaYen;
    public TextRef Reason { get; } = Reason;
}

/// <summary>
/// Immutable settlement receipt emitted after <see cref="IFinance.Transfer"/> completes (B24).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TransferResult(
    NamespacedId TransactionId,
    long DeltaYen,
    long BalanceAfterYen,
    PortStatus Status
)
{
    public NamespacedId TransactionId { get; } = TransactionId;
    public long DeltaYen { get; } = DeltaYen;
    public long BalanceAfterYen { get; } = BalanceAfterYen;
    public PortStatus Status { get; } = Status;
}

/// <summary>
/// Queries shop balance and ledger history, executes atomic transfers, and emits booked and settled events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces direct economy <c>Spend</c>/<c>Earn</c> mutations for
/// dealer purchases, collector trades, and custom fees without double-crediting register receipts.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.FinanceAdapter</c>. Validates owner, transaction ID,
/// category, day, amount, and reason; invokes native <c>Spend</c> or <c>Earn</c> atomically once
/// per unique transaction ID; treats already-paid register receipts strictly as observations (never
/// issuing a second <c>Earn</c>); and emits <see cref="Completed"/> with the resulting balance.</para>
/// </remarks>
public interface IFinance
{
    /// <summary>Queries the current shop cash balance in yen.</summary>
    IQuery<WorldKey, long> Balance { get; }

    /// <summary>Queries immutable ledger history rows for the current world.</summary>
    IQuery<WorldKey, IReadOnlyList<LedgerRow>> Ledger { get; }

    /// <summary>Emitted when a native or mod ledger entry is booked.</summary>
    IEventSource<Change> Booked { get; }

    /// <summary>Submits an atomic, idempotent debit or credit ledger transfer (B24).</summary>
    ICommand<LedgerTransfer> Transfer { get; }

    /// <summary>Emitted when a submitted <see cref="Transfer"/> settles or fails (B24).</summary>
    IEventSource<TransferResult> Completed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PriceInput(NamespacedId Product, int BaseYen, int Quantity, int Day)
{
    public NamespacedId Product { get; } = Product;
    public int BaseYen { get; } = BaseYen;
    public int Quantity { get; } = Quantity;
    public int Day { get; } = Day;
}

/// <summary>
/// Pricing evaluation channel passed into <see cref="IPricing.ResolvePrice"/> (B12).
/// </summary>
public enum PriceChannel
{
    /// <summary>Customer-facing retail shelf price.</summary>
    Shelf = 0,

    /// <summary>Distributor wholesale purchase cost.</summary>
    Wholesale = 1,

    /// <summary>Physical price tag initialization or refresh.</summary>
    Tag = 2,
}

/// <summary>
/// Rich pricing context distinguishing shelf, wholesale, and tag phases plus paired packs (B12).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PriceContext(
    NamespacedId Product,
    NamespacedId? PairedPack,
    int Day,
    PriceChannel Channel,
    int ExistingYen,
    int BaseYen
)
{
    public NamespacedId Product { get; } = Product;
    public NamespacedId? PairedPack { get; } = PairedPack;
    public int Day { get; } = Day;
    public PriceChannel Channel { get; } = Channel;
    public int ExistingYen { get; } = ExistingYen;
    public int BaseYen { get; } = BaseYen;
}

/// <summary>
/// Command payload seeding an initial tag price while optionally preserving player overrides (B12).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PriceSeed(NamespacedId Product, int DefaultYen, bool PreserveOverride)
{
    public NamespacedId Product { get; } = Product;
    public int DefaultYen { get; } = DefaultYen;
    public bool PreserveOverride { get; } = PreserveOverride;
}

/// <summary>
/// Queries retail prices, decorates wholesale/shelf/tag quotes, and seeds linked price tags.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>Market.Wholesale</c> and
/// <c>PriceTags.Make</c> for buzz discounts, custom product tag defaults, and live price updates.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PriceAdapter</c>. Passes product, paired pack, day,
/// channel, existing price, and base yen through <see cref="ResolvePrice"/>; enforces the native
/// wholesale round-to-ten invariant on wholesale quotes; and executes <see cref="Seed"/> once per
/// product without clobbering player-set shelf overrides when <see cref="PriceSeed.PreserveOverride"/>
/// is true.</para>
/// </remarks>
public interface IPricing
{
    /// <summary>Queries the active shelf price in yen for a product ID.</summary>
    IQuery<NamespacedId, int> Price { get; }

    /// <summary>Decorates quantity-based retail price quotes.</summary>
    IDecorators<PriceInput, int> Quote { get; }

    /// <summary>Cancellable event emitted before a product's price updates.</summary>
    IEventSource<Intent> Updating { get; }

    /// <summary>Emitted after a product's price changes.</summary>
    IEventSource<Change> Changed { get; }

    /// <summary>Decorates channel-aware pricing across shelf, wholesale, and price-tag phases (B12).</summary>
    IDecorators<PriceContext, int> ResolvePrice { get; }

    /// <summary>Seeds a default tag price while honoring player overrides (B12).</summary>
    ICommand<PriceSeed> Seed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct DemandInput(
    NamespacedId Product,
    NamespacedId Segment,
    int PriceYen,
    double Baseline
)
{
    public NamespacedId Product { get; } = Product;
    public NamespacedId Segment { get; } = Segment;
    public int PriceYen { get; } = PriceYen;
    public double Baseline { get; } = Baseline;
}

/// <summary>
/// Decorates customer product appeal scores and recommendations and queries demand trends.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony postfixes on <c>DemandModel.Appeal</c> for
/// release-day buzz boosts and custom popularity curves.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DemandAdapter</c>. Binds <c>DemandModel.Appeal</c> via
/// a single gateway, clamps composed appeal multipliers safely, and avoids allocations on hot paths.</para>
/// </remarks>
public interface IDemand
{
    /// <summary>Decorates customer appeal score relative to the native baseline.</summary>
    IDecorators<DemandInput, double> Score { get; }

    /// <summary>Decorates recommended product selection for a customer segment.</summary>
    IDecorators<DemandInput, NamespacedId> Recommend { get; }

    /// <summary>Queries the current trend score for a product ID.</summary>
    IQuery<NamespacedId, double> Trend { get; }
}
