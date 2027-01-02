using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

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

public interface IShelves
{
    IQuery<Handle, SlotView> Slot { get; }
    IDecorators<SlotView, Pose> Place { get; }
    IEventSource<Intent> Placing { get; }
    IEventSource<Change> Changed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct StockMove(Revision From, Revision To, Item Goods)
{
    public Revision From { get; } = From;
    public Revision To { get; } = To;
    public Item Goods { get; } = Goods;
}

public interface IStorage
{
    IQuery<Handle, IReadOnlyList<Item>> Rack { get; }
    IQuery<NamespacedId, int> Available { get; }
    ICommand<StockMove> Move { get; }
    IEventSource<Change> Changed { get; }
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

public interface IRestock
{
    IDecorators<RestockInput, RestockPlan> Plan { get; }
    IEventSource<Change> Assigned { get; }
    IEventSource<Change> Completed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct BoxView(NamespacedId Size, Area Inside, IReadOnlyList<Item> Items)
{
    public NamespacedId Size { get; } = Size;
    public Area Inside { get; } = Inside;
    public IReadOnlyList<Item> Items { get; } = SnapshotList.Copy(Items);
}

public interface IStockPresentation
{
    IQuery<Handle, BoxView> Box { get; }
    IDecorators<BoxView, IReadOnlyList<Pose>> Pack { get; }
    IEventSource<Change> Invalidated { get; }
    ILeaseBroker<Handle, Asset> Cover { get; }
}
