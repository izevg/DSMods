namespace DojinshiShop.ModsBase.Domain.Sdk.Events;

public interface IEventSource<T>
    where T : struct
{
    EventSubscription Subscribe(EventPriority priority, EventListener<T> listener);
}

public interface IEventBus
{
    EventSubscription Subscribe<T>(EventPriority priority, EventListener<T> listener)
        where T : struct;

    EventOutcome Publish<T>(in T value)
        where T : struct;
}
