using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

internal sealed class EnvironmentDefaults : IDaylight, IExterior
{
    private static readonly EnvironmentDefaults Instance = new();

    private EnvironmentDefaults() { }

    IQuery<WorldKey, LightView> IDaylight.Time => Unavailable.Query<WorldKey, LightView>();
    IDecorators<LightView, float> IDaylight.Exposure => Unavailable.Decorators<LightView, float>();
    IEventSource<Change> IDaylight.Phase => Unavailable.Events<Change>();

    IQuery<WorldKey, bool> IExterior.Reflections => Unavailable.Query<WorldKey, bool>();
    ILeaseBroker<Handle, int> IExterior.ReflectionInterval => Unavailable.Leases<int>();
    IEventSource<Change> IExterior.Changed => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IDaylight>("daylight", Instance);
        services.RegisterDefault<IExterior>("exterior", Instance);
    }
}
