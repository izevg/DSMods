using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct FloorView(
    NamespacedId Level,
    IReadOnlyList<Area> KeepOut,
    long Revision
)
{
    public NamespacedId Level { get; } = Level;
    public IReadOnlyList<Area> KeepOut { get; } = SnapshotList.Copy(KeepOut);
    public long Revision { get; } = Revision;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PlacementInput(NamespacedId Furniture, Pose Pose, Area Footprint)
{
    public NamespacedId Furniture { get; } = Furniture;
    public Pose Pose { get; } = Pose;
    public Area Footprint { get; } = Footprint;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PlacementVerdict(bool Allowed, NamespacedId? Issue)
{
    public bool Allowed { get; } = Allowed;
    public NamespacedId? Issue { get; } = Issue;
}

public interface IFloorPlan
{
    IQuery<WorldKey, FloorView> Plan { get; }
    IDecorators<PlacementInput, PlacementVerdict> Placement { get; }
    IEventSource<Change> Rebuilt { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RouteInput(Handle Agent, Vector3 From, Vector3 To)
{
    public Handle Agent { get; } = Agent;
    public Vector3 From { get; } = From;
    public Vector3 To { get; } = To;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ObstacleInput(Revision Obstacle, Area Bounds, bool Mandatory)
{
    public Revision Obstacle { get; } = Obstacle;
    public Area Bounds { get; } = Bounds;
    public bool Mandatory { get; } = Mandatory;
}

public interface INavigation
{
    IQuery<RouteInput, IReadOnlyList<Vector3>> Route { get; }
    IDecorators<ObstacleInput, bool> Obstacle { get; }
    IEventSource<Change> Topology { get; }
}

public interface IDoors
{
    IQuery<Handle, bool> Open { get; }
    IEventSource<Intent> Toggling { get; }
    IEventSource<Change> Changed { get; }
}
