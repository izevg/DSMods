using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

internal sealed class InventoryDefaults : IShelves, IStorage, IRestock, IStockPresentation
{
    private static readonly InventoryDefaults Instance = new();

    private InventoryDefaults() { }

    IQuery<Handle, SlotView> IShelves.Slot => Unavailable.Query<Handle, SlotView>();
    IDecorators<SlotView, Pose> IShelves.Place => Unavailable.Decorators<SlotView, Pose>();
    IEventSource<Intent> IShelves.Placing => Unavailable.Events<Intent>();
    IEventSource<Change> IShelves.Changed => Unavailable.Events<Change>();

    IQuery<Handle, IReadOnlyList<Item>> IStorage.Rack =>
        Unavailable.Query<Handle, IReadOnlyList<Item>>();
    IQuery<NamespacedId, int> IStorage.Available => Unavailable.Query<NamespacedId, int>();
    ICommand<StockMove> IStorage.Move => Unavailable.Command<StockMove>();
    IEventSource<Change> IStorage.Changed => Unavailable.Events<Change>();

    IDecorators<RestockInput, RestockPlan> IRestock.Plan =>
        Unavailable.Decorators<RestockInput, RestockPlan>();
    IEventSource<Change> IRestock.Assigned => Unavailable.Events<Change>();
    IEventSource<Change> IRestock.Completed => Unavailable.Events<Change>();

    IQuery<Handle, BoxView> IStockPresentation.Box => Unavailable.Query<Handle, BoxView>();
    IDecorators<BoxView, IReadOnlyList<Pose>> IStockPresentation.Pack =>
        Unavailable.Decorators<BoxView, IReadOnlyList<Pose>>();
    IEventSource<Change> IStockPresentation.Invalidated => Unavailable.Events<Change>();
    ILeaseBroker<Handle, Asset> IStockPresentation.Cover => Unavailable.Leases<Asset>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IShelves>("shelves", Instance);
        services.RegisterDefault<IStorage>("storage", Instance);
        services.RegisterDefault<IRestock>("restock", Instance);
        services.RegisterDefault<IStockPresentation>("stockpresentation", Instance);
    }
}
