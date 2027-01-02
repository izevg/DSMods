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

public interface IOrders
{
    IContentRegistry<SupplierSpec> Suppliers { get; }
    ICommand<Purchase> Place { get; }
    IDecorators<Purchase, int> Delivery { get; }
    IEventSource<Change> Delivered { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct DrinkSpec(TextRef Title, Asset Art, int PriceYen)
{
    public TextRef Title { get; } = Title;
    public Asset Art { get; } = Art;
    public int PriceYen { get; } = PriceYen;
}

public interface IVending
{
    IContentRegistry<DrinkSpec> Drinks { get; }
    IQuery<Handle, IReadOnlyList<Item>> Contents { get; }
    IEventSource<Intent> Dispensing { get; }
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

public interface IExpansion
{
    IContentRegistry<UpgradeSpec> Upgrades { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Owned { get; }
    IDecorators<GateInput, bool> Allowed { get; }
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

public interface IReputation
{
    IQuery<WorldKey, float> Rating { get; }
    IDecorators<RatingInput, float> Score { get; }
    IEventSource<Change> Reviewed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SimulationView(int Day, int Visitors, int Inventory)
{
    public int Day { get; } = Day;
    public int Visitors { get; } = Visitors;
    public int Inventory { get; } = Inventory;
}

public interface ISimulation
{
    IQuery<WorldKey, SimulationView> Snapshot { get; }
    IDecorators<SimulationView, int> Forecast { get; }
}
