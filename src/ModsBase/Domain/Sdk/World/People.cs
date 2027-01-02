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

/// <summary>
/// Queries active customer state, decorates browsing goals, and emits arrival and departure events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces <c>FindObjectsByType&lt;CustomerAgent&gt;</c> loops and
/// direct agent state hooks for shopper analytics and browsing behavior mods.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CustomersAdapter</c>. Tracks live customer handles
/// through <see cref="IEntityIndex"/> and validates handle generations on every state query.</para>
/// </remarks>
public interface ICustomers
{
    /// <summary>Queries the mood, goal, and basket snapshot for a customer handle.</summary>
    IQuery<Handle, CustomerView> State { get; }

    /// <summary>Decorates a customer's next browsing goal.</summary>
    IDecorators<CustomerView, NamespacedId> Browse { get; }

    /// <summary>Emitted when a customer arrives at the shop.</summary>
    IEventSource<Change> Arrived { get; }

    /// <summary>Cancellable event emitted before a customer leaves the shop.</summary>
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

/// <summary>
/// Transactional restocker step action returned by <see cref="IStaff.Step"/> (B10).
/// </summary>
public enum TripAction
{
    /// <summary>Continue the default native restocker state transition.</summary>
    Continue = 0,

    /// <summary>Redirect the staff agent to a replacement shelf slot.</summary>
    Retarget = 1,

    /// <summary>Group an additional same-shelf stack into the current multi-item trip.</summary>
    Group = 2,

    /// <summary>Return carried leftovers back to storage.</summary>
    Return = 3,

    /// <summary>Abort the current restock task and reconcile carried cargo safely.</summary>
    Abort = 4,
}

/// <summary>
/// Immutable descriptor of an item stack carried by a staff agent during a restock trip (B10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CarriedCargo(
    Item Goods,
    Handle SourceBox,
    Pose Origin,
    bool HasOrigin
)
{
    public Item Goods { get; } = Goods;
    public Handle SourceBox { get; } = SourceBox;
    public Pose Origin { get; } = Origin;
    public bool HasOrigin { get; } = HasOrigin;
}

/// <summary>
/// Pre/post restocker state transition snapshot passed to <see cref="IStaff.Step"/> (B10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TripStep(
    Revision Agent,
    Revision Task,
    NamespacedId PreviousState,
    NamespacedId NextState,
    bool RanOriginal,
    Handle SourceBox,
    Handle TargetSlot,
    int Hops,
    IReadOnlyList<CarriedCargo> Carried
)
{
    public Revision Agent { get; } = Agent;
    public Revision Task { get; } = Task;
    public NamespacedId PreviousState { get; } = PreviousState;
    public NamespacedId NextState { get; } = NextState;
    public bool RanOriginal { get; } = RanOriginal;
    public Handle SourceBox { get; } = SourceBox;
    public Handle TargetSlot { get; } = TargetSlot;
    public int Hops { get; } = Hops;
    public IReadOnlyList<CarriedCargo> Carried { get; } = SnapshotList.Copy(Carried);
}

/// <summary>
/// Decorated staff restocker transition decision committed atomically by the host (B10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TripDecision(TripAction Action, Handle TargetSlot, int Hops)
{
    public TripAction Action { get; } = Action;
    public Handle TargetSlot { get; } = TargetSlot;
    public int Hops { get; } = Hops;
}

/// <summary>
/// Immutable settlement event emitted after a staff restock trip step commits or rolls back (B10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TripOutcome(
    Revision Agent,
    Revision Task,
    TripAction Action,
    int PlacedCount,
    int ReturnedCount,
    bool Succeeded
)
{
    public Revision Agent { get; } = Agent;
    public Revision Task { get; } = Task;
    public TripAction Action { get; } = Action;
    public int PlacedCount { get; } = PlacedCount;
    public int ReturnedCount { get; } = ReturnedCount;
    public bool Succeeded { get; } = Succeeded;
}

/// <summary>
/// Registers staff roles, queries rosters, decorates job assignments and restocker trip steps, and emits outcomes.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>StaffAgent.Restocker</c>,
/// <c>StaffAgent.PutOne</c>, <c>StaffAgent.NextRowFor</c>, <c>StaffAgent.ReturnLeftovers</c>,
/// <c>StaffAgent.SaveCarried</c>, and private field access to <c>rs</c>/<c>task</c>/<c>carrying</c>/<c>hops</c>.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StaffAdapter</c>. Generates typed field accessors once at
/// startup; snapshots pre/post state, <c>RanOriginal</c>, revisions, source/slot handles, hops, and
/// carried stacks; commits <see cref="TripAction"/> decisions as one host transaction sharing a
/// single credit journal for storage, placement, and save serialization; emits extra carried stacks
/// once on save capture; and clears ambient state in <c>finally</c> blocks.</para>
/// </remarks>
public interface IStaff
{
    /// <summary>Registry of staff role definitions.</summary>
    IContentRegistry<RoleSpec> Roles { get; }

    /// <summary>Queries the hired staff role IDs in the current world.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Roster { get; }

    /// <summary>Decorates staff job assignment decisions.</summary>
    IDecorators<StaffInput, NamespacedId> Assign { get; }

    /// <summary>Emitted when a new staff member is hired.</summary>
    IEventSource<Change> Hired { get; }

    /// <summary>Decorates transactional restocker trip state transitions (B10).</summary>
    IDecorators<TripStep, TripDecision> Step { get; }

    /// <summary>Emitted when a staff restock trip step settles (B10).</summary>
    IEventSource<TripOutcome> Settled { get; }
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

/// <summary>
/// Decorates staff skill experience gain, queries skill levels, and registers staff training conversations.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Customizes staff skill leveling curves and training chatter without
/// patching private skill tables.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StaffTrainingAdapter</c>. Validates staff handle
/// generations and clamps decorated skill deltas safely.</para>
/// </remarks>
public interface IStaffTraining
{
    /// <summary>Decorates skill experience gain for a staff member.</summary>
    IDecorators<SkillInput, int> Gain { get; }

    /// <summary>Queries the current skill level of a staff member.</summary>
    IQuery<SkillInput, int> Level { get; }

    /// <summary>Registry of staff training conversation triggers.</summary>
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

/// <summary>
/// Decorates checkout queue line selection, queries queue lengths, and emits queue advancement events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Balances customer register queues without patching
/// <c>CustomerAgent</c> queue loops directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.QueuesAdapter</c>. Validates chosen queue handles against
/// <see cref="QueueInput.Lines"/> before applying assignments.</para>
/// </remarks>
public interface IQueues
{
    /// <summary>Decorates which queue line handle an agent joins.</summary>
    IDecorators<QueueInput, Handle> Choose { get; }

    /// <summary>Queries the number of agents waiting in a queue handle.</summary>
    IQuery<Handle, int> Waiting { get; }

    /// <summary>Emitted when a queue advances.</summary>
    IEventSource<Change> Advanced { get; }
}
