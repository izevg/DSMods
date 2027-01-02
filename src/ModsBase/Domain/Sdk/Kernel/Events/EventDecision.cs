using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Sdk.Events;

public enum EventPriority
{
    Highest = 0,
    High = 1,
    Normal = 2,
    Low = 3,
    Monitor = 4,
}

public interface ICancellableEvent
{
    NamespacedId Operation { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct EventDecision(bool Cancel, NamespacedId? Reason)
{
    public bool Cancel { get; } = Cancel;

    public NamespacedId? Reason { get; } = Reason;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct EventOutcome(bool Cancelled, string? Owner, NamespacedId? Reason)
{
    public bool Cancelled { get; } = Cancelled;

    public string? Owner { get; } = Owner;

    public NamespacedId? Reason { get; } = Reason;
}

public delegate EventDecision EventListener<T>(in T value, in EventOutcome current)
    where T : struct;
