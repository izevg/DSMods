using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IDaylight"/> and <see cref="IExterior"/> (B19).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DaylightAdapter</c> and <c>ExteriorAdapter</c> (composing
/// exposure, HDRI, fog, and star dome leases per time revision and streaming owned street scenery
/// layers through <see cref="IEntityIndex"/> and <see cref="Domain.Sdk.Engine.ISurfaceStyles"/>).
/// </remarks>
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
    ILeaseBroker<Handle, SkyLayer> IExterior.Sky => Unavailable.Leases<SkyLayer>();
    IContentRegistry<StreetLayer> IExterior.Layers => Unavailable.Registry<StreetLayer>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IDaylight>("daylight", Instance);
        services.RegisterDefault<IExterior>("exterior", Instance);
    }
}
