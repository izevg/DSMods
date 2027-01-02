using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IOrders"/> (B11), <see cref="IVending"/>,
/// <see cref="IExpansion"/>, <see cref="IReputation"/>, and <see cref="ISimulation"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.OrdersAdapter</c> (unified cart snapshots, validated
/// <c>SetCartQty</c> edits, and offer validation across goods, furniture, and capsules with
/// <c>finally</c>-safe request cleanup), <c>VendingAdapter</c>, <c>ExpansionAdapter</c>,
/// <c>ReputationAdapter</c>, and <c>SimulationAdapter</c>.
/// </remarks>
internal sealed class OperationsDefaults : IOrders, IVending, IExpansion, IReputation, ISimulation
{
    private static readonly OperationsDefaults Instance = new();

    private OperationsDefaults() { }

    IContentRegistry<SupplierSpec> IOrders.Suppliers => Unavailable.Registry<SupplierSpec>();
    ICommand<Purchase> IOrders.Place => Unavailable.Command<Purchase>();
    IDecorators<Purchase, int> IOrders.Delivery => Unavailable.Decorators<Purchase, int>();
    IEventSource<Change> IOrders.Delivered => Unavailable.Events<Change>();
    IQuery<WorldKey, CartSnapshot> IOrders.Cart => Unavailable.Query<WorldKey, CartSnapshot>();
    ICommand<CartEdit> IOrders.Edit => Unavailable.Command<CartEdit>();
    IDecorators<OfferRequest, OfferVerdict> IOrders.Validate =>
        Unavailable.Decorators<OfferRequest, OfferVerdict>();

    IContentRegistry<DrinkSpec> IVending.Drinks => Unavailable.Registry<DrinkSpec>();
    IQuery<Handle, IReadOnlyList<Item>> IVending.Contents =>
        Unavailable.Query<Handle, IReadOnlyList<Item>>();
    IEventSource<Intent> IVending.Dispensing => Unavailable.Events<Intent>();
    IEventSource<Change> IVending.Dispensed => Unavailable.Events<Change>();

    IContentRegistry<UpgradeSpec> IExpansion.Upgrades => Unavailable.Registry<UpgradeSpec>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IExpansion.Owned =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    IDecorators<GateInput, bool> IExpansion.Allowed => Unavailable.Decorators<GateInput, bool>();
    IEventSource<Change> IExpansion.Applied => Unavailable.Events<Change>();

    IQuery<WorldKey, float> IReputation.Rating => Unavailable.Query<WorldKey, float>();
    IDecorators<RatingInput, float> IReputation.Score =>
        Unavailable.Decorators<RatingInput, float>();
    IEventSource<Change> IReputation.Reviewed => Unavailable.Events<Change>();

    IQuery<WorldKey, SimulationView> ISimulation.Snapshot =>
        Unavailable.Query<WorldKey, SimulationView>();
    IDecorators<SimulationView, int> ISimulation.Forecast =>
        Unavailable.Decorators<SimulationView, int>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IOrders>("orders", Instance);
        services.RegisterDefault<IVending>("vending", Instance);
        services.RegisterDefault<IExpansion>("expansion", Instance);
        services.RegisterDefault<IReputation>("reputation", Instance);
        services.RegisterDefault<ISimulation>("simulation", Instance);
    }
}
