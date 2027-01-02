using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk.Hosting;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ServiceKey<T>(NamespacedId Id)
    where T : class
{
    public NamespacedId Id { get; } = Id;

    public bool IsSystem => Id.IsDefault;
}

public interface IServiceRegistry
{
    CapabilityDescriptor Describe<T>(ServiceKey<T> key)
        where T : class;

    T Get<T>(ServiceKey<T> key)
        where T : class;

    bool TryGet<T>(out T? service)
        where T : class;

    bool TryGet<T>(ServiceKey<T> key, out T? service)
        where T : class;

    PortStatus Provide<T>(ServiceKey<T> key, Version version, T service)
        where T : class;
}
