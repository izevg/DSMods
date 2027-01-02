using System;

namespace DojinshiShop.ModsBase.Domain.Sdk.Leases;

public interface ILease : IDisposable
{
    bool IsCurrent { get; }

    long Generation { get; }
}
