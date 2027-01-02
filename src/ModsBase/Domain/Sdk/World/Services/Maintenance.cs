using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct Cell(NamespacedId Level, int X, int Y)
{
    public NamespacedId Level { get; } = Level;
    public int X { get; } = X;
    public int Y { get; } = Y;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct DirtInput(Cell Cell, float Previous, float Amount)
{
    public Cell Cell { get; } = Cell;
    public float Previous { get; } = Previous;
    public float Amount { get; } = Amount;
}

/// <summary>
/// Queries floor dirt cells, decorates dirt deposition, submits mop commands, and observes dirt changes.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony hooks on <c>DirtGrid</c> and <c>CleanSystem</c>
/// for custom cleaning balance and grime tracking.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CleaningAdapter</c>. Validates cell bounds per floor level
/// and applies clamped dirt deltas with zero hot-path allocations.</para>
/// </remarks>
public interface ICleaning
{
    /// <summary>Queries current dirt intensity in a floor cell.</summary>
    IQuery<Cell, float> Dirt { get; }

    /// <summary>Decorates dirt deposit amount applied to a cell.</summary>
    IDecorators<DirtInput, float> Deposit { get; }

    /// <summary>Emitted when dirt grid cells change.</summary>
    IEventSource<Change> Changed { get; }

    /// <summary>Submits a command to clean a floor cell.</summary>
    ICommand<Cell> Mop { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RobotView(Handle Robot, Vector3 Position, Handle Dock, float Charge)
{
    public Handle Robot { get; } = Robot;
    public Vector3 Position { get; } = Position;
    public Handle Dock { get; } = Dock;
    public float Charge { get; } = Charge;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RouteRequest(Handle Robot, Vector3 Destination, long Topology)
{
    public Handle Robot { get; } = Robot;
    public Vector3 Destination { get; } = Destination;
    public long Topology { get; } = Topology;
}

/// <summary>
/// Queries robot vacuum state, decorates target selection and path planning, and emits docking events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>RobotVac.PickTarget</c>,
/// <c>PathTo</c>, and <c>Park</c> for improved autonomous vacuum routing.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.RobotVacuumsAdapter</c>. Tracks robot handles via
/// <see cref="IEntityIndex"/> and invalidates routes when <see cref="INavigation.Topology"/> advances.</para>
/// </remarks>
public interface IRobotVacuums
{
    /// <summary>Queries live position, dock handle, and battery charge for a robot handle.</summary>
    IQuery<Handle, RobotView> State { get; }

    /// <summary>Decorates target cleaning position chosen by a robot vacuum.</summary>
    IDecorators<RobotView, Vector3> Target { get; }

    /// <summary>Decorates the planned waypoint path for a robot vacuum.</summary>
    IDecorators<RouteRequest, IReadOnlyList<Vector3>> Path { get; }

    /// <summary>Emitted when a robot vacuum docks or undocks.</summary>
    IEventSource<Change> Docked { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct UpkeepInput(NamespacedId Level, int Clutter, int Day)
{
    public NamespacedId Level { get; } = Level;
    public int Clutter { get; } = Clutter;
    public int Day { get; } = Day;
}

/// <summary>
/// Queries shop maintenance upkeep cost, decorates upkeep fees, and emits upkeep clearance events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adjusts daily upkeep costs based on clutter or shop upgrades
/// without patching private billing calculations.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.UpkeepAdapter</c>. Evaluates non-negative fee decorators
/// once per billing cycle.</para>
/// </remarks>
public interface IUpkeep
{
    /// <summary>Queries the active daily upkeep cost in yen.</summary>
    IQuery<WorldKey, int> Cost { get; }

    /// <summary>Decorates computed daily upkeep fee.</summary>
    IDecorators<UpkeepInput, int> Fee { get; }

    /// <summary>Emitted after daily upkeep charges settle.</summary>
    IEventSource<Change> Cleared { get; }
}
