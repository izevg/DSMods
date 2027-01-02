using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IShopCycle"/>, <see cref="IFinance"/> (B24),
/// <see cref="IPricing"/> (B12), and <see cref="IDemand"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ShopCycleAdapter</c>, <c>FinanceAdapter</c> (atomic,
/// idempotent <c>Spend</c>/<c>Earn</c> transfers without double-crediting register receipts),
/// <c>PriceAdapter</c> (channel-aware shelf/wholesale/tag resolution with round-to-ten wholesale
/// rounding and override-preserving seeding), and <c>DemandAdapter</c>.
/// </remarks>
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
    ICommand<LedgerTransfer> IFinance.Transfer => Unavailable.Command<LedgerTransfer>();
    IEventSource<TransferResult> IFinance.Completed => Unavailable.Events<TransferResult>();

    IQuery<NamespacedId, int> IPricing.Price => Unavailable.Query<NamespacedId, int>();
    IDecorators<PriceInput, int> IPricing.Quote => Unavailable.Decorators<PriceInput, int>();
    IEventSource<Intent> IPricing.Updating => Unavailable.Events<Intent>();
    IEventSource<Change> IPricing.Changed => Unavailable.Events<Change>();
    IDecorators<PriceContext, int> IPricing.ResolvePrice =>
        Unavailable.Decorators<PriceContext, int>();
    ICommand<PriceSeed> IPricing.Seed => Unavailable.Command<PriceSeed>();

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
