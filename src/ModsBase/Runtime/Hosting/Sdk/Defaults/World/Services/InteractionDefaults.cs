using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IPlayer"/>, <see cref="IInteraction"/> (B03),
/// and <see cref="IInspection"/> (B04).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PlayerAdapter</c>, <c>InteractionAdapter</c> (unified
/// raycast prompt composer with generation checks and suppression), and <c>InspectAdapter</c>
/// (compiled <c>InspectScreen</c>/<c>InspectMode</c> view snapshots and input routing through
/// <see cref="Domain.Sdk.Presentation.IInputFocus"/>).
/// </remarks>
internal sealed class InteractionDefaults : IPlayer, IInteraction, IInspection
{
    private static readonly InteractionDefaults Instance = new();

    private InteractionDefaults() { }

    IQuery<Handle, IReadOnlyList<Item>> IPlayer.Hands =>
        Unavailable.Query<Handle, IReadOnlyList<Item>>();
    IDecorators<ReachInput, float> IPlayer.Reach => Unavailable.Decorators<ReachInput, float>();
    IEventSource<Intent> IPlayer.Picking => Unavailable.Events<Intent>();
    IEventSource<Change> IPlayer.Dropped => Unavailable.Events<Change>();

    IContentRegistry<ActionSpec> IInteraction.Actions => Unavailable.Registry<ActionSpec>();
    IQuery<Handle, Handle> IInteraction.Focus => Unavailable.Query<Handle, Handle>();
    IEventSource<Intent> IInteraction.Using => Unavailable.Events<Intent>();
    IEventSource<Change> IInteraction.Used => Unavailable.Events<Change>();
    IDecorators<FocusHit, PromptDecision> IInteraction.Resolve =>
        Unavailable.Decorators<FocusHit, PromptDecision>();

    IQuery<WorldKey, Handle> IInspection.Current => Unavailable.Query<WorldKey, Handle>();
    ILeaseBroker<Handle, float> IInspection.FieldOfView => Unavailable.Leases<float>();
    IEventSource<Intent> IInspection.Beginning => Unavailable.Events<Intent>();
    IEventSource<Change> IInspection.Ended => Unavailable.Events<Change>();
    IQuery<Handle, InspectView> IInspection.View => Unavailable.Query<Handle, InspectView>();
    IDecorators<InspectInput, InputDecision> IInspection.Route =>
        Unavailable.Decorators<InspectInput, InputDecision>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IPlayer>("player", Instance);
        services.RegisterDefault<IInteraction>("interaction", Instance);
        services.RegisterDefault<IInspection>("inspection", Instance);
    }
}
