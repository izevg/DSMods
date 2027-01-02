using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IShelves"/> (B08), <see cref="IStorage"/> (B07),
/// <see cref="IRestock"/> (B09), and <see cref="IStockPresentation"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ShelfAdapter</c> (unified row-mode registry and
/// intersected row acceptance), <c>StorageAdapter</c> (rack-indexed <c>StoredBox</c> snapshots and
/// source selection), <c>RestockAdapter</c> (immutable batch planning and task reconciliation on
/// <c>RestockPlanner.Plan</c>/<c>NextRestock</c>), and <c>StockPresentationAdapter</c>.
/// </remarks>
internal sealed class InventoryDefaults : IShelves, IStorage, IRestock, IStockPresentation
{
    private static readonly InventoryDefaults Instance = new();

    private InventoryDefaults() { }

    IQuery<Handle, SlotView> IShelves.Slot => Unavailable.Query<Handle, SlotView>();
    IDecorators<SlotView, Pose> IShelves.Place => Unavailable.Decorators<SlotView, Pose>();
    IEventSource<Intent> IShelves.Placing => Unavailable.Events<Intent>();
    IEventSource<Change> IShelves.Changed => Unavailable.Events<Change>();
    IContentRegistry<RowMode> IShelves.Modes => Unavailable.Registry<RowMode>();
    ICommand<SetMode> IShelves.Select => Unavailable.Command<SetMode>();
    IDecorators<RowCandidate, bool> IShelves.Accept => Unavailable.Decorators<RowCandidate, bool>();

    IQuery<Handle, IReadOnlyList<Item>> IStorage.Rack =>
        Unavailable.Query<Handle, IReadOnlyList<Item>>();
    IQuery<NamespacedId, int> IStorage.Available => Unavailable.Query<NamespacedId, int>();
    ICommand<StockMove> IStorage.Move => Unavailable.Command<StockMove>();
    IEventSource<Change> IStorage.Changed => Unavailable.Events<Change>();
    IDecorators<SourceQuery, SourceChoice> IStorage.Source =>
        Unavailable.Decorators<SourceQuery, SourceChoice>();
    IQuery<Revision, StockSnapshot> IStorage.Lines => Unavailable.Query<Revision, StockSnapshot>();

    IDecorators<RestockInput, RestockPlan> IRestock.Plan =>
        Unavailable.Decorators<RestockInput, RestockPlan>();
    IEventSource<Change> IRestock.Assigned => Unavailable.Events<Change>();
    IEventSource<Change> IRestock.Completed => Unavailable.Events<Change>();
    IDecorators<PlanBatch, TaskBatch> IRestock.PlanMany =>
        Unavailable.Decorators<PlanBatch, TaskBatch>();
    IDecorators<TaskChoice, TaskChoice> IRestock.Select =>
        Unavailable.Decorators<TaskChoice, TaskChoice>();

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
