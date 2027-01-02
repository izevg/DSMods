using System.Collections.Generic;

namespace DojinshiShop.ModsBase.Domain.Sdk.Registries;

public interface IRegistry<TId, TEntry>
    where TId : notnull
{
    int Count { get; }

    bool IsFrozen { get; }

    bool TryGet(TId id, out TEntry entry);

    IReadOnlyList<TId> Ids { get; }
}

public interface IContentRegistry<TEntry> : IRegistry<NamespacedId, TEntry>
{
    PortStatus Register(NamespacedId id, TEntry entry);
}
