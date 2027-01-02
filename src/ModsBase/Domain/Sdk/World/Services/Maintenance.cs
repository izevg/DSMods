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

public interface ICleaning
{
    IQuery<Cell, float> Dirt { get; }
    IDecorators<DirtInput, float> Deposit { get; }
    IEventSource<Change> Changed { get; }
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

public interface IRobotVacuums
{
    IQuery<Handle, RobotView> State { get; }
    IDecorators<RobotView, Vector3> Target { get; }
    IDecorators<RouteRequest, IReadOnlyList<Vector3>> Path { get; }
    IEventSource<Change> Docked { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct UpkeepInput(NamespacedId Level, int Clutter, int Day)
{
    public NamespacedId Level { get; } = Level;
    public int Clutter { get; } = Clutter;
    public int Day { get; } = Day;
}

public interface IUpkeep
{
    IQuery<WorldKey, int> Cost { get; }
    IDecorators<UpkeepInput, int> Fee { get; }
    IEventSource<Change> Cleared { get; }
}
