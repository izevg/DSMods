using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CustomerView(
    Handle Customer,
    NamespacedId Mood,
    NamespacedId Goal,
    IReadOnlyList<Item> Basket
)
{
    public Handle Customer { get; } = Customer;
    public NamespacedId Mood { get; } = Mood;
    public NamespacedId Goal { get; } = Goal;
    public IReadOnlyList<Item> Basket { get; } = SnapshotList.Copy(Basket);
}

public interface ICustomers
{
    IQuery<Handle, CustomerView> State { get; }
    IDecorators<CustomerView, NamespacedId> Browse { get; }
    IEventSource<Change> Arrived { get; }
    IEventSource<Intent> Leaving { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RoleSpec(
    TextRef Name,
    int WageYen,
    IReadOnlyList<NamespacedId> Skills
)
{
    public TextRef Name { get; } = Name;
    public int WageYen { get; } = WageYen;
    public IReadOnlyList<NamespacedId> Skills { get; } = SnapshotList.Copy(Skills);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct StaffInput(
    Handle Staff,
    NamespacedId Role,
    IReadOnlyList<NamespacedId> Jobs
)
{
    public Handle Staff { get; } = Staff;
    public NamespacedId Role { get; } = Role;
    public IReadOnlyList<NamespacedId> Jobs { get; } = SnapshotList.Copy(Jobs);
}

public interface IStaff
{
    IContentRegistry<RoleSpec> Roles { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Roster { get; }
    IDecorators<StaffInput, NamespacedId> Assign { get; }
    IEventSource<Change> Hired { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SkillInput(Handle Staff, NamespacedId Skill, int Current)
{
    public Handle Staff { get; } = Staff;
    public NamespacedId Skill { get; } = Skill;
    public int Current { get; } = Current;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TalkSpec(NamespacedId Role, NamespacedId Line, NamespacedId Trigger)
{
    public NamespacedId Role { get; } = Role;
    public NamespacedId Line { get; } = Line;
    public NamespacedId Trigger { get; } = Trigger;
}

public interface IStaffTraining
{
    IDecorators<SkillInput, int> Gain { get; }
    IQuery<SkillInput, int> Level { get; }
    IContentRegistry<TalkSpec> Conversations { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct QueueInput(
    Handle Agent,
    IReadOnlyList<Handle> Lines,
    Vector3 Position
)
{
    public Handle Agent { get; } = Agent;
    public IReadOnlyList<Handle> Lines { get; } = SnapshotList.Copy(Lines);
    public Vector3 Position { get; } = Position;
}

public interface IQueues
{
    IDecorators<QueueInput, Handle> Choose { get; }
    IQuery<Handle, int> Waiting { get; }
    IEventSource<Change> Advanced { get; }
}
