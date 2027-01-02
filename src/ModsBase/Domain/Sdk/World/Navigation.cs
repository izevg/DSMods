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

/// <summary>
/// Queries floor plan keep-out bounds, decorates furniture placement rules, and observes floor rebuilds.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>FloorPlan.Parse</c>/<c>Defaults</c>
/// and placement controllers for custom clearance and keep-out zones.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.FloorPlanAdapter</c>. Publishes immutable keep-out
/// snapshots per layout revision and evaluates <see cref="Placement"/> without mutating floor geometry.</para>
/// </remarks>
public interface IFloorPlan
{
    /// <summary>Queries the active floor plan geometry and keep-out areas.</summary>
    IQuery<WorldKey, FloorView> Plan { get; }

    /// <summary>Decorates furniture placement legality checks.</summary>
    IDecorators<PlacementInput, PlacementVerdict> Placement { get; }

    /// <summary>Emitted after the floor plan rebuilds.</summary>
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

/// <summary>
/// Queries agent navigation paths, arbitrates dynamic obstacles, and emits navmesh topology changes.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Coordinates custom encounter obstacles, door/box clearance, and
/// pathfinding queries without raw Unity NavMesh scraping.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.NavigationAdapter</c>. Indexes obstacles incrementally
/// on fixture/box lifecycle callbacks, emits <see cref="Topology"/> only for solid changes, and
/// serves zero-reflection path queries.</para>
/// </remarks>
public interface INavigation
{
    /// <summary>Queries a computed navigation waypoint route between two positions.</summary>
    IQuery<RouteInput, IReadOnlyList<Vector3>> Route { get; }

    /// <summary>Decorates whether a candidate obstacle blocks agent navigation.</summary>
    IDecorators<ObstacleInput, bool> Obstacle { get; }

    /// <summary>Emitted when navigation obstacle topology changes.</summary>
    IEventSource<Change> Topology { get; }
}

/// <summary>
/// Queries door open states and emits door toggle intents and post-change events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony hooks on <c>Door.Toggle</c>/<c>Snap</c> for
/// staff doorway clearance and custom access rules.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DoorsAdapter</c>. Tracks doors via
/// <see cref="IEntityIndex"/> and brackets door toggles with cancellable <see cref="Toggling"/> intents.</para>
/// </remarks>
public interface IDoors
{
    /// <summary>Queries whether a door handle is currently open.</summary>
    IQuery<Handle, bool> Open { get; }

    /// <summary>Cancellable event emitted before a door toggles state.</summary>
    IEventSource<Intent> Toggling { get; }

    /// <summary>Emitted after a door finishes opening or closing.</summary>
    IEventSource<Change> Changed { get; }
}
