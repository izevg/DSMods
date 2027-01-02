using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

internal sealed class EmptyRegistry<TEntry> : IContentRegistry<TEntry>
{
    internal static EmptyRegistry<TEntry> Instance { get; } = new();

    private EmptyRegistry() { }

    public int Count => 0;

    public bool IsFrozen => true;

    public IReadOnlyList<NamespacedId> Ids => FrozenListView<NamespacedId>.Empty;

    public bool TryGet(NamespacedId id, out TEntry entry)
    {
        entry = default!;
        return false;
    }

    public PortStatus Register(NamespacedId id, TEntry entry) => PortStatus.Unavailable;
}
