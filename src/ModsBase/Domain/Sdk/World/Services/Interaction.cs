using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ReachInput(Handle Actor, Handle Target, float Distance)
{
    public Handle Actor { get; } = Actor;
    public Handle Target { get; } = Target;
    public float Distance { get; } = Distance;
}

/// <summary>
/// Queries items held by the player, decorates interaction reach, and emits pickup/drop events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>PlayerHands.Pickup</c>,
/// <c>AddToStack</c>, and <c>Carryable.Drop</c> for reach adjustments and carry telemetry.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PlayerAdapter</c>. Brackets pickups with cancellable
/// <see cref="Picking"/> intents and coordinates physical item swaps with <see cref="IItemCustody"/>.</para>
/// </remarks>
public interface IPlayer
{
    /// <summary>Queries the immutable list of items currently held by a player handle.</summary>
    IQuery<Handle, IReadOnlyList<Item>> Hands { get; }

    /// <summary>Decorates maximum interaction reach distance.</summary>
    IDecorators<ReachInput, float> Reach { get; }

    /// <summary>Cancellable event emitted before the player picks up an item.</summary>
    IEventSource<Intent> Picking { get; }

    /// <summary>Emitted after the player drops or places an item.</summary>
    IEventSource<Change> Dropped { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ActionSpec(TextRef Label, NamespacedId Binding, NamespacedId Handler)
{
    public TextRef Label { get; } = Label;
    public NamespacedId Binding { get; } = Binding;
    public NamespacedId Handler { get; } = Handler;
}

/// <summary>
/// Disposition returned by <see cref="IInteraction.Resolve"/> for world aim prompts (B03).
/// </summary>
public enum PromptDisposition
{
    /// <summary>Leave prior prompt and handler untouched.</summary>
    Pass = 0,

    /// <summary>Append a secondary action prompt alongside the native prompt.</summary>
    Append = 1,

    /// <summary>Replace the prompt label and action ID with the mod's decision.</summary>
    Replace = 2,

    /// <summary>Consume and suppress native interaction handling for this hit.</summary>
    Consume = 3,
}

/// <summary>
/// Snapshot of the player's current raycast hit and accumulated prompt context (B03).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct FocusHit(
    Handle Actor,
    NamespacedId? HeldProduct,
    Handle Fixture,
    Vector3 HitPoint,
    NamespacedId? PreviousAction,
    TextRef PreviousPrompt,
    bool Handled
)
{
    public Handle Actor { get; } = Actor;
    public NamespacedId? HeldProduct { get; } = HeldProduct;
    public Handle Fixture { get; } = Fixture;
    public Vector3 HitPoint { get; } = HitPoint;
    public NamespacedId? PreviousAction { get; } = PreviousAction;
    public TextRef PreviousPrompt { get; } = PreviousPrompt;
    public bool Handled { get; } = Handled;
}

/// <summary>
/// Composed interaction prompt decision returned by <see cref="IInteraction.Resolve"/> (B03).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PromptDecision(
    PromptDisposition Disposition,
    NamespacedId? ActionId,
    TextRef Label
)
{
    public PromptDisposition Disposition { get; } = Disposition;
    public NamespacedId? ActionId { get; } = ActionId;
    public TextRef Label { get; } = Label;
}

/// <summary>
/// Registers contextual interaction actions, composes hit-dependent prompts, and emits use events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>DepthHook.Hook</c>,
/// <c>GachaHook.Hook</c>, <c>Interactor.Finish</c>, and <c>DepthGame.OpenRackSettings</c> for
/// custom prompts on curtains, TVs, showcases, encounters, and shelves.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.InteractionAdapter</c>. Collects actor, held product,
/// fixture handle, hit point, and previous prompt once from the native hook chain; composes
/// <see cref="PromptDisposition"/> decisions in deterministic priority order; re-validates target
/// handle generation on execution; respects earlier vetoes; and never patches peer plugins.</para>
/// </remarks>
public interface IInteraction
{
    /// <summary>Registry of named contextual interaction actions.</summary>
    IContentRegistry<ActionSpec> Actions { get; }

    /// <summary>Queries the currently focused target handle for an actor.</summary>
    IQuery<Handle, Handle> Focus { get; }

    /// <summary>Cancellable event emitted before a focused interaction executes.</summary>
    IEventSource<Intent> Using { get; }

    /// <summary>Emitted after a focused interaction executes.</summary>
    IEventSource<Change> Used { get; }

    /// <summary>Decorates hit-dependent interaction prompts, fallback priorities, and suppression (B03).</summary>
    IDecorators<FocusHit, PromptDecision> Resolve { get; }
}

/// <summary>
/// Immutable snapshot of the currently inspected item, its format, flags, and open frame (B04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct InspectView(
    Handle Target,
    NamespacedId Product,
    GoodsFormat Format,
    int OpenedFrame,
    bool Sample,
    bool CanTake
)
{
    public Handle Target { get; } = Target;
    public NamespacedId Product { get; } = Product;
    public GoodsFormat Format { get; } = Format;
    public int OpenedFrame { get; } = OpenedFrame;
    public bool Sample { get; } = Sample;
    public bool CanTake { get; } = CanTake;
}

/// <summary>
/// Input event context routed through <see cref="IInspection.Route"/> while inspecting an item (B04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct InspectInput(
    Handle Target,
    NamespacedId Action,
    int Frame,
    bool Repeat
)
{
    public Handle Target { get; } = Target;
    public NamespacedId Action { get; } = Action;
    public int Frame { get; } = Frame;
    public bool Repeat { get; } = Repeat;
}

/// <summary>
/// Queries live inspect-screen snapshots, routes inspect input actions, leases FOV, and emits inspect events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>InspectScreen.SyncButtons</c>,
/// <c>InspectScreen.Look</c>, <c>InspectScreen.Tick</c>, <c>InspectScreen.OnPad</c>,
/// <c>InspectScreen.HandleBack</c>, and private field reads on <c>InspectScreen.m</c>/<c>openedFrame</c>.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.InspectAdapter</c>. Snapshots <c>InspectMode.product</c>,
/// model ID, format, sample/take flags, and <c>openedFrame</c> once per inspect change via compiled
/// publicized bindings; binds <c>SyncButtons</c> and <c>Look</c> once; routes <c>Tick</c>, pad, and
/// <c>Back</c> through <see cref="Presentation.IInputFocus"/> suppressing only consumed actions; and
/// releases leases cleanly on hide or end.</para>
/// </remarks>
public interface IInspection
{
    /// <summary>Queries the handle of the currently inspected object.</summary>
    IQuery<WorldKey, Handle> Current { get; }

    /// <summary>Leases a camera field-of-view override during inspection.</summary>
    ILeaseBroker<Handle, float> FieldOfView { get; }

    /// <summary>Cancellable event emitted before inspection begins.</summary>
    IEventSource<Intent> Beginning { get; }

    /// <summary>Emitted when inspection ends.</summary>
    IEventSource<Change> Ended { get; }

    /// <summary>Queries the detailed inspect view including product ID, format, flags, and open frame (B04).</summary>
    IQuery<Handle, InspectView> View { get; }

    /// <summary>Decorates inspect-screen key, look, pad, and back input consumption (B04).</summary>
    IDecorators<InspectInput, InputDecision> Route { get; }
}
