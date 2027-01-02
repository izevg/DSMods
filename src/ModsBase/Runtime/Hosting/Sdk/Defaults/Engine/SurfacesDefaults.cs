using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Engine;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ISurfaceStyles"/> (C02).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SurfaceAdapter</c>. Resolves semantic renderer slots via
/// <see cref="Domain.Sdk.World.IEntityIndex"/>, caches shader property IDs once at attach, merges
/// property blocks or owned clones atomically, and restores prior slot values on lease disposal.
/// </remarks>
internal sealed class SurfacesDefaults : ISurfaceStyles
{
    private static readonly SurfacesDefaults Instance = new();

    private SurfacesDefaults() { }

    IContentRegistry<SurfaceRecipe> ISurfaceStyles.Recipes => Unavailable.Registry<SurfaceRecipe>();
    ILeaseBroker<SurfaceSlot, SurfaceStyle> ISurfaceStyles.Apply =>
        Unavailable.Leases<SurfaceSlot, SurfaceStyle>();
    IQuery<SurfaceSlot, SurfaceView> ISurfaceStyles.Inspect =>
        Unavailable.Query<SurfaceSlot, SurfaceView>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ISurfaceStyles>("surfacestyles", Instance);
    }
}
