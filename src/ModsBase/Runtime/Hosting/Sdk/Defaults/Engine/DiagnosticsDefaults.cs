using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Engine;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;

internal sealed class DiagnosticsDefaults : ITelemetry, IBootStatus, IDeveloperStatus
{
    private static readonly DiagnosticsDefaults Instance = new();

    private DiagnosticsDefaults() { }

    IQuery<NamespacedId, Metric> ITelemetry.Sample => Unavailable.Query<NamespacedId, Metric>();
    IEventSource<Metric> ITelemetry.Frame => Unavailable.Events<Metric>();
    ICommand<Metric> ITelemetry.Measure => Unavailable.Command<Metric>();

    IQuery<WorldKey, bool> IBootStatus.Ready => Unavailable.Query<WorldKey, bool>();
    IEventSource<Change> IBootStatus.Phase => Unavailable.Events<Change>();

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
