using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Engine;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ITelemetry"/>, <see cref="IBootStatus"/> (B22),
/// and <see cref="IDeveloperStatus"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.TelemetryAdapter</c>, <c>BootAdapter</c> (owning one
/// loader iterator at <c>HsPlayerBoot.BootUnderLoader</c> with bounded step execution and progress
/// leases), and <c>DeveloperStatusAdapter</c>.
/// </remarks>
internal sealed class DiagnosticsDefaults : ITelemetry, IBootStatus, IDeveloperStatus
{
    private static readonly DiagnosticsDefaults Instance = new();

    private DiagnosticsDefaults() { }

    IQuery<NamespacedId, Metric> ITelemetry.Sample => Unavailable.Query<NamespacedId, Metric>();
    IEventSource<Metric> ITelemetry.Frame => Unavailable.Events<Metric>();
    ICommand<Metric> ITelemetry.Measure => Unavailable.Command<Metric>();

    IQuery<WorldKey, bool> IBootStatus.Ready => Unavailable.Query<WorldKey, bool>();
    IEventSource<Change> IBootStatus.Phase => Unavailable.Events<Change>();
    ILeaseBroker<Handle, BootNotice> IBootStatus.Progress => Unavailable.Leases<BootNotice>();
    ICommand<BootStep> IBootStatus.Enqueue => Unavailable.Command<BootStep>();

    IQuery<WorldKey, bool> IDeveloperStatus.Cheats => Unavailable.Query<WorldKey, bool>();
    IQuery<WorldKey, bool> IDeveloperStatus.Showcase => Unavailable.Query<WorldKey, bool>();
    IQuery<WorldKey, bool> IDeveloperStatus.DiagnosticRun => Unavailable.Query<WorldKey, bool>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ITelemetry>("telemetry", Instance);
        services.RegisterDefault<IBootStatus>("bootstatus", Instance);
        services.RegisterDefault<IDeveloperStatus>("developerstatus", Instance);
    }
}
