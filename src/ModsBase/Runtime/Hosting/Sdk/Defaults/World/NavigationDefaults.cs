using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

internal sealed class NavigationDefaults : IFloorPlan, INavigation, IDoors
{
    private static readonly NavigationDefaults Instance = new();

    private NavigationDefaults() { }

    IQuery<WorldKey, FloorView> IFloorPlan.Plan => Unavailable.Query<WorldKey, FloorView>();
    IDecorators<PlacementInput, PlacementVerdict> IFloorPlan.Placement =>
        Unavailable.Decorators<PlacementInput, PlacementVerdict>();
    IEventSource<Change> IFloorPlan.Rebuilt => Unavailable.Events<Change>();

    IQuery<RouteInput, IReadOnlyList<Vector3>> INavigation.Route =>
        Unavailable.Query<RouteInput, IReadOnlyList<Vector3>>();
    IDecorators<ObstacleInput, bool> INavigation.Obstacle =>
        Unavailable.Decorators<ObstacleInput, bool>();
    IEventSource<Change> INavigation.Topology => Unavailable.Events<Change>();

    IQuery<Handle, bool> IDoors.Open => Unavailable.Query<Handle, bool>();
    IEventSource<Intent> IDoors.Toggling => Unavailable.Events<Intent>();
    IEventSource<Change> IDoors.Changed => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IFloorPlan>("floorplan", Instance);
        services.RegisterDefault<INavigation>("navigation", Instance);
        services.RegisterDefault<IDoors>("doors", Instance);
    }
}
