using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ICheckout"/>, <see cref="ICounterLayout"/> (B01),
/// and <see cref="IPayments"/> (B02).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CheckoutAdapter</c> (owning checkout sessions and
/// atomic <see cref="ICounterLayout.Orient"/> writes without accumulating offsets) and
/// <c>TillAdapter</c> (validating strict note/coin row permutations on <c>Register.TillSpots</c>).
/// </remarks>
internal sealed class CheckoutDefaults : ICheckout, ICounterLayout, IPayments
{
    private static readonly CheckoutDefaults Instance = new();

    private CheckoutDefaults() { }

    IQuery<Handle, SessionView> ICheckout.Session => Unavailable.Query<Handle, SessionView>();
    IEventSource<Intent> ICheckout.Beginning => Unavailable.Events<Intent>();
    IEventSource<Intent> ICheckout.Scanning => Unavailable.Events<Intent>();
    IEventSource<Change> ICheckout.Scanned => Unavailable.Events<Change>();
    IEventSource<Change> ICheckout.Cleared => Unavailable.Events<Change>();

    IDecorators<LayoutInput, LayoutPlan> ICounterLayout.Place =>
        Unavailable.Decorators<LayoutInput, LayoutPlan>();
    IDecorators<LayoutInput, LayoutPlan> ICounterLayout.Bag =>
        Unavailable.Decorators<LayoutInput, LayoutPlan>();
    ILeaseBroker<Handle, CounterRequest> ICounterLayout.Geometry =>
        Unavailable.Leases<CounterRequest>();
    IDecorators<LinePose, Pose3> ICounterLayout.Orient => Unavailable.Decorators<LinePose, Pose3>();

    IQuery<Handle, int> IPayments.Due => Unavailable.Query<Handle, int>();
    IDecorators<Tender, int> IPayments.ChangeDue => Unavailable.Decorators<Tender, int>();
    IEventSource<Intent> IPayments.Paying => Unavailable.Events<Intent>();
    IEventSource<Change> IPayments.Paid => Unavailable.Events<Change>();
    IDecorators<TillRow, TillOrder> IPayments.Arrange =>
        Unavailable.Decorators<TillRow, TillOrder>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ICheckout>("checkout", Instance);
        services.RegisterDefault<ICounterLayout>("counterlayout", Instance);
        services.RegisterDefault<IPayments>("payments", Instance);
    }
}
