using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk.Hosting;

[Flags]
public enum CapabilityAccess
{
    None = 0,
    Read = 1,
    Subscribe = 2,
    Decorate = 4,
    Register = 8,
    Lease = 16,
    Schedule = 32,
    Persist = 64,
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CapabilityDescriptor(
    NamespacedId Id,
    Version Version,
    string Provider,
    CapabilityAccess Access,
    PortStatus Status
)
{
    public NamespacedId Id { get; } = Id;

    public Version Version { get; } = Version;

    public string Provider { get; } = Provider ?? string.Empty;

    public CapabilityAccess Access { get; } = Access;

    public PortStatus Status { get; } = Status;
}
