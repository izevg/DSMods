using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk.Registries;

[StructLayout(LayoutKind.Auto)]
public readonly record struct RegistryKey<TEntry>(NamespacedId Id)
{
    public NamespacedId Id { get; } = Id;
}

public interface IRegistryHub
{
    IContentRegistry<TEntry> Define<TEntry>(RegistryKey<TEntry> catalog);

    IRegistry<NamespacedId, TEntry> Read<TEntry>(RegistryKey<TEntry> catalog);
}
