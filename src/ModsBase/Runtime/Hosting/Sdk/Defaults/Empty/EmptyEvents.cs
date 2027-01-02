using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

internal static class InertSubscription
{
    internal static EventSubscription Instance { get; } = new(null);
}

internal sealed class EmptyEvents<T> : IEventSource<T>
    where T : struct
{
    internal static EmptyEvents<T> Instance { get; } = new();

    private EmptyEvents() { }

    public EventSubscription Subscribe(EventPriority priority, EventListener<T> listener) =>
        InertSubscription.Instance;
}
