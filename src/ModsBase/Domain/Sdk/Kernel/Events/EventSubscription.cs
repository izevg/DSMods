using System;
using System.Threading;

namespace DojinshiShop.ModsBase.Domain.Sdk.Events;

public sealed class EventSubscription : IDisposable
{
    private Action? _remove;

    public EventSubscription(Action? remove) => _remove = remove;

    public bool IsActive => Volatile.Read(ref _remove) is not null;

    public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
}
