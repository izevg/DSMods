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

public interface IShopCycle
{
    IQuery<WorldKey, DayView> Day { get; }
    IEventSource<Intent> Opening { get; }
    IEventSource<Change> Closed { get; }
    IDecorators<DayView, float> Duration { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LedgerRow(NamespacedId Category, long AmountYen, int Day)
{
    public NamespacedId Category { get; } = Category;
    public long AmountYen { get; } = AmountYen;
    public int Day { get; } = Day;
}

public interface IFinance
{
    IQuery<WorldKey, long> Balance { get; }
    IQuery<WorldKey, IReadOnlyList<LedgerRow>> Ledger { get; }
    IEventSource<Change> Booked { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PriceInput(NamespacedId Product, int BaseYen, int Quantity, int Day)
{
    public NamespacedId Product { get; } = Product;
    public int BaseYen { get; } = BaseYen;
    public int Quantity { get; } = Quantity;
    public int Day { get; } = Day;
}

public interface IPricing
{
    IQuery<NamespacedId, int> Price { get; }
    IDecorators<PriceInput, int> Quote { get; }
    IEventSource<Intent> Updating { get; }
    IEventSource<Change> Changed { get; }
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

public interface IDemand
{
    IDecorators<DemandInput, double> Score { get; }
    IDecorators<DemandInput, NamespacedId> Recommend { get; }
    IQuery<NamespacedId, double> Trend { get; }
}
