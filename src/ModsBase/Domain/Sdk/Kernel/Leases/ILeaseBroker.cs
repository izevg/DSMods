using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk.Leases;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LeaseKey<TKey, TRequest>(NamespacedId Channel)
    where TKey : notnull
{
    public NamespacedId Channel { get; } = Channel;
}

public interface ILeaseBroker
{
    ILeaseBroker<TKey, TRequest> For<TKey, TRequest>(LeaseKey<TKey, TRequest> key)
        where TKey : notnull;
}

public interface ILeaseBroker<TKey, TRequest>
    where TKey : notnull
{
    PortResult<ILease?> TryAcquire(TKey key, TRequest request);
}
