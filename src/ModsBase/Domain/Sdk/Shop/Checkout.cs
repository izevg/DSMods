using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.Shop;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SessionView(
    Handle Register,
    long Revision,
    NamespacedId Step,
    IReadOnlyList<Item> Basket
)
{
    public Handle Register { get; } = Register;
    public long Revision { get; } = Revision;
    public NamespacedId Step { get; } = Step;
    public IReadOnlyList<Item> Basket { get; } = SnapshotList.Copy(Basket);
}

public interface ICheckout
{
    IQuery<Handle, SessionView> Session { get; }
    IEventSource<Intent> Beginning { get; }
    IEventSource<Intent> Scanning { get; }
    IEventSource<Change> Scanned { get; }
    IEventSource<Change> Cleared { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LayoutInput(
    Revision Session,
    Area Surface,
    IReadOnlyList<Area> Occupied,
    Area Goods
)
{
    public Revision Session { get; } = Session;
    public Area Surface { get; } = Surface;
    public IReadOnlyList<Area> Occupied { get; } = SnapshotList.Copy(Occupied);
    public Area Goods { get; } = Goods;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LayoutPlan(Pose Target, int Stack, float Duration)
{
    public Pose Target { get; } = Target;
    public int Stack { get; } = Stack;
    public float Duration { get; } = Duration;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterRequest(float WidthMeters, NamespacedId Profile)
{
    public float WidthMeters { get; } = WidthMeters;
    public NamespacedId Profile { get; } = Profile;
}

public interface ICounterLayout
{
    IDecorators<LayoutInput, LayoutPlan> Place { get; }
    IDecorators<LayoutInput, LayoutPlan> Bag { get; }
    ILeaseBroker<Handle, CounterRequest> Geometry { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Tender(Handle Session, NamespacedId Method, int DueYen, int PaidYen)
{
    public Handle Session { get; } = Session;
    public NamespacedId Method { get; } = Method;
    public int DueYen { get; } = DueYen;
    public int PaidYen { get; } = PaidYen;
}

public interface IPayments
{
    IQuery<Handle, int> Due { get; }
    IDecorators<Tender, int> ChangeDue { get; }
    IEventSource<Intent> Paying { get; }
    IEventSource<Change> Paid { get; }
}
