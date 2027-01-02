using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Engine;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;

internal sealed class RenderingDefaults : IRenderBudgets, ILighting, IVisibility, IMeshAssets
{
    private static readonly RenderingDefaults Instance = new();

    private RenderingDefaults() { }

    IQuery<WorldKey, QualityView> IRenderBudgets.Quality =>
        Unavailable.Query<WorldKey, QualityView>();
    IDecorators<ShadowInput, float> IRenderBudgets.Shadows =>
        Unavailable.Decorators<ShadowInput, float>();
    ILeaseBroker<Handle, float> IRenderBudgets.ShadowDistance => Unavailable.Leases<float>();
    ILeaseBroker<Handle, int> IRenderBudgets.Atlas => Unavailable.Leases<int>();

    IDecorators<LightInput, int> ILighting.Tier => Unavailable.Decorators<LightInput, int>();
    IQuery<Handle, int> ILighting.Cost => Unavailable.Query<Handle, int>();
    ILeaseBroker<Handle, bool> ILighting.Shadows => Unavailable.Leases<bool>();

    IQuery<Handle, PortalView> IVisibility.Portals => Unavailable.Query<Handle, PortalView>();
    IDecorators<VisibilityInput, bool> IVisibility.Visible =>
        Unavailable.Decorators<VisibilityInput, bool>();
    ILeaseBroker<Handle, bool> IVisibility.VisibleState => Unavailable.Leases<bool>();

    IQuery<Handle, Area> IMeshAssets.Bounds => Unavailable.Query<Handle, Area>();
    ILeaseBroker<Handle, Asset> IMeshAssets.SharedMesh => Unavailable.Leases<Asset>();
    IEventSource<Change> IMeshAssets.Retiring => Unavailable.Events<Change>();
    ICommand<Revision> IMeshAssets.Invalidate => Unavailable.Command<Revision>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IRenderBudgets>("renderbudgets", Instance);
        services.RegisterDefault<ILighting>("lighting", Instance);
        services.RegisterDefault<IVisibility>("visibility", Instance);
        services.RegisterDefault<IMeshAssets>("meshassets", Instance);
    }
}
