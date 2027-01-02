using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ICustomers"/>, <see cref="IStaff"/> (B10),
/// <see cref="IStaffTraining"/>, and <see cref="IQueues"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CustomersAdapter</c>, <c>StaffAdapter</c> (compiled
/// agent-state field accessors, transactional <see cref="IStaff.Step"/> transitions sharing one
/// credit journal, and extra-cargo save capture), <c>StaffTrainingAdapter</c>, and
/// <c>QueuesAdapter</c>.
/// </remarks>
internal sealed class PeopleDefaults : ICustomers, IStaff, IStaffTraining, IQueues
{
    private static readonly PeopleDefaults Instance = new();

    private PeopleDefaults() { }

    IQuery<Handle, CustomerView> ICustomers.State => Unavailable.Query<Handle, CustomerView>();
    IDecorators<CustomerView, NamespacedId> ICustomers.Browse =>
        Unavailable.Decorators<CustomerView, NamespacedId>();
    IEventSource<Change> ICustomers.Arrived => Unavailable.Events<Change>();
    IEventSource<Intent> ICustomers.Leaving => Unavailable.Events<Intent>();

    IContentRegistry<RoleSpec> IStaff.Roles => Unavailable.Registry<RoleSpec>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IStaff.Roster =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    IDecorators<StaffInput, NamespacedId> IStaff.Assign =>
        Unavailable.Decorators<StaffInput, NamespacedId>();
    IEventSource<Change> IStaff.Hired => Unavailable.Events<Change>();
    IDecorators<TripStep, TripDecision> IStaff.Step =>
        Unavailable.Decorators<TripStep, TripDecision>();
    IEventSource<TripOutcome> IStaff.Settled => Unavailable.Events<TripOutcome>();

    IDecorators<SkillInput, int> IStaffTraining.Gain => Unavailable.Decorators<SkillInput, int>();
    IQuery<SkillInput, int> IStaffTraining.Level => Unavailable.Query<SkillInput, int>();
    IContentRegistry<TalkSpec> IStaffTraining.Conversations => Unavailable.Registry<TalkSpec>();

    IDecorators<QueueInput, Handle> IQueues.Choose => Unavailable.Decorators<QueueInput, Handle>();
    IQuery<Handle, int> IQueues.Waiting => Unavailable.Query<Handle, int>();
    IEventSource<Change> IQueues.Advanced => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ICustomers>("customers", Instance);
        services.RegisterDefault<IStaff>("staff", Instance);
        services.RegisterDefault<IStaffTraining>("stafftraining", Instance);
        services.RegisterDefault<IQueues>("queues", Instance);
    }
}
