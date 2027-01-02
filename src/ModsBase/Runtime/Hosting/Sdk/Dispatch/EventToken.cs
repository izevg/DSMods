using System;
using System.Threading;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;

internal sealed class EventToken(Action onDispose)
{
    private int _active = 1;

    internal bool Active => Volatile.Read(ref _active) != 0;

    internal void Deactivate()
    {
        if (Interlocked.Exchange(ref _active, 0) != 0)
        {
            onDispose();
        }
    }
}
