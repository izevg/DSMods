using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;

namespace DojinshiShop.ModsBase.Domain.Sdk.Engine;

[StructLayout(LayoutKind.Auto)]
public readonly record struct Metric(NamespacedId Name, long Frame, double Value)
{
    public NamespacedId Name { get; } = Name;
    public long Frame { get; } = Frame;
    public double Value { get; } = Value;
}

/// <summary>
/// Publishes and queries per-frame runtime telemetry metrics for performance diagnostics.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>Stopwatch</c> probes and private slow-log
/// scraping with structured metric streams.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.TelemetryAdapter</c>. Aggregates bounded ring-buffered
/// metric samples with zero heap allocations on steady-state reads and writes.</para>
/// </remarks>
public interface ITelemetry
{
    /// <summary>Queries the latest sample of a named metric.</summary>
    IQuery<NamespacedId, Metric> Sample { get; }

    /// <summary>Emitted with metric updates on sampled frames.</summary>
    IEventSource<Metric> Frame { get; }

    /// <summary>Submits a mod-authored metric measurement.</summary>
    ICommand<Metric> Measure { get; }
}

/// <summary>
/// Lease payload reporting preparation progress on the game's boot loader screen (B22).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct BootNotice(TextRef Message, float Fraction, bool Cancellable)
{
    public TextRef Message { get; } = Message;
    public float Fraction { get; } = Fraction;
    public bool Cancellable { get; } = Cancellable;
}

/// <summary>
/// Command payload enqueueing a bounded content-preparation step into the boot loader (B22).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct BootStep(NamespacedId Id, TextRef Label, int Order)
{
    public NamespacedId Id { get; } = Id;
    public TextRef Label { get; } = Label;
    public int Order { get; } = Order;
}

/// <summary>
/// Tracks game boot readiness and attaches bounded preparation steps and progress notices to the loader.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony postfixes wrapping
/// <c>HsPlayerBoot.BootUnderLoader(SaveData)</c> enumerators to prepare content packs and display
/// boot progress text.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.BootAdapter</c>. Owns one loader iterator at
/// <c>BootUnderLoader</c>, attaches bounded preparation jobs ordered by <see cref="BootStep.Order"/>,
/// merges progress text and cancellation state via <see cref="Progress"/> leases, and disposes the
/// iterator while restoring prior UI atomically on fault or completion.</para>
/// </remarks>
public interface IBootStatus
{
    /// <summary>Queries whether the world boot sequence has completed.</summary>
    IQuery<WorldKey, bool> Ready { get; }

    /// <summary>Emitted when boot phases advance.</summary>
    IEventSource<Change> Phase { get; }

    /// <summary>Leases loader progress message and completion fraction display (B22).</summary>
    ILeaseBroker<Handle, BootNotice> Progress { get; }

    /// <summary>Enqueues a bounded preparation step into the boot sequence (B22).</summary>
    ICommand<BootStep> Enqueue { get; }
}

/// <summary>
/// Queries active developer, showcase, and diagnostic probe flags in the host session.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Allows mods to adapt behavior cleanly during automated smoke
/// probes or showcase builds without inspecting command-line arguments or private flags.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DeveloperStatusAdapter</c>. Reads immutable session
/// flags initialized once during host startup with fail-closed defaults.</para>
/// </remarks>
public interface IDeveloperStatus
{
    /// <summary>Queries whether developer cheats are enabled.</summary>
    IQuery<WorldKey, bool> Cheats { get; }

    /// <summary>Queries whether showcase mode is active.</summary>
    IQuery<WorldKey, bool> Showcase { get; }

    /// <summary>Queries whether a diagnostic verification run is active.</summary>
    IQuery<WorldKey, bool> DiagnosticRun { get; }
}
