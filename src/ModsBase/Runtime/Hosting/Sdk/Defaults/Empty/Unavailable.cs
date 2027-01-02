using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

internal static class Unavailable
{
    internal static IQuery<TRequest, TResult> Query<TRequest, TResult>() =>
        EmptyQuery<TRequest, TResult>.Instance;

    internal static ICommand<TRequest> Command<TRequest>() => EmptyCommand<TRequest>.Instance;

    internal static IEventSource<T> Events<T>()
        where T : struct => EmptyEvents<T>.Instance;

    internal static IDecorators<TContext, TResult> Decorators<TContext, TResult>() =>
        EmptyDecorators<TContext, TResult>.Instance;

    internal static IContentRegistry<TEntry> Registry<TEntry>() => EmptyRegistry<TEntry>.Instance;

    internal static ILeaseBroker<Handle, TRequest> Leases<TRequest>() =>
        EmptyLeases<Handle, TRequest>.Instance;

    internal static ILeaseBroker<TKey, TRequest> Leases<TKey, TRequest>()
        where TKey : notnull => EmptyLeases<TKey, TRequest>.Instance;
}
