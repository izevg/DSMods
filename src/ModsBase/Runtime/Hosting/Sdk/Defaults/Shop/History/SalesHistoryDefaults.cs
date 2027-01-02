using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ISalesHistory"/> (C11).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.HistoryAdapter</c>. Indexes <c>GameState</c> sales,
/// orders, inventory, and wholesale costs once per save generation, updates incrementally on till
/// receipts, separates observed receipt facts from reconstructed inventory, and streams exact lines
/// via <see cref="ISalesHistory.Sold"/>.
/// </remarks>
internal sealed class SalesHistoryDefaults : ISalesHistory
{
    private static readonly SalesHistoryDefaults Instance = new();

    private SalesHistoryDefaults() { }

    IQuery<SalesRange, SalesSnapshot> ISalesHistory.Read =>
        Unavailable.Query<SalesRange, SalesSnapshot>();
    IEventSource<SaleLine> ISalesHistory.Sold => Unavailable.Events<SaleLine>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ISalesHistory>("saleshistory", Instance);
    }
}
