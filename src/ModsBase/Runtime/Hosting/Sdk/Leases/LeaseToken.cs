using System;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;

internal sealed class LeaseToken(long generation, Action<LeaseToken> release) : ILease
{
    private int _active = 1;

    public bool IsCurrent => Volatile.Read(ref _active) != 0;

    public long Generation { get; } = generation;

    internal void MarkStale() => Interlocked.Exchange(ref _active, 0);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _active, 0) != 0)
        {
            release(this);
        }
    }
}
