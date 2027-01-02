using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

internal sealed class EconomyDefaults : IShopCycle, IFinance, IPricing, IDemand
{
    private static readonly EconomyDefaults Instance = new();

    private EconomyDefaults() { }

    IQuery<WorldKey, DayView> IShopCycle.Day => Unavailable.Query<WorldKey, DayView>();
    IEventSource<Intent> IShopCycle.Opening => Unavailable.Events<Intent>();
    IEventSource<Change> IShopCycle.Closed => Unavailable.Events<Change>();
    IDecorators<DayView, float> IShopCycle.Duration => Unavailable.Decorators<DayView, float>();

    IQuery<WorldKey, long> IFinance.Balance => Unavailable.Query<WorldKey, long>();
    IQuery<WorldKey, IReadOnlyList<LedgerRow>> IFinance.Ledger =>
        Unavailable.Query<WorldKey, IReadOnlyList<LedgerRow>>();
    IEventSource<Change> IFinance.Booked => Unavailable.Events<Change>();

    IQuery<NamespacedId, int> IPricing.Price => Unavailable.Query<NamespacedId, int>();
    IDecorators<PriceInput, int> IPricing.Quote => Unavailable.Decorators<PriceInput, int>();
    IEventSource<Intent> IPricing.Updating => Unavailable.Events<Intent>();
    IEventSource<Change> IPricing.Changed => Unavailable.Events<Change>();

    IDecorators<DemandInput, double> IDemand.Score => Unavailable.Decorators<DemandInput, double>();
    IDecorators<DemandInput, NamespacedId> IDemand.Recommend =>
        Unavailable.Decorators<DemandInput, NamespacedId>();
    IQuery<NamespacedId, double> IDemand.Trend => Unavailable.Query<NamespacedId, double>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IShopCycle>("shopcycle", Instance);
        services.RegisterDefault<IFinance>("finance", Instance);
        services.RegisterDefault<IPricing>("pricing", Instance);
        services.RegisterDefault<IDemand>("demand", Instance);
    }
}
