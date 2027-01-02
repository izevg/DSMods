using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.Engine;

[StructLayout(LayoutKind.Auto)]
public readonly record struct Metric(NamespacedId Name, long Frame, double Value)
{
    public NamespacedId Name { get; } = Name;
    public long Frame { get; } = Frame;
    public double Value { get; } = Value;
}

public interface ITelemetry
{
    IQuery<NamespacedId, Metric> Sample { get; }
    IEventSource<Metric> Frame { get; }
    ICommand<Metric> Measure { get; }
}

public interface IBootStatus
{
    IQuery<WorldKey, bool> Ready { get; }
    IEventSource<Change> Phase { get; }
}

public interface IDeveloperStatus
{
    IQuery<WorldKey, bool> Cheats { get; }
    IQuery<WorldKey, bool> Showcase { get; }
    IQuery<WorldKey, bool> DiagnosticRun { get; }
}
