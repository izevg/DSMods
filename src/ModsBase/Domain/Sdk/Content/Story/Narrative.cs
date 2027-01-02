using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct StorySpec(NamespacedId First, TextRef Title, NamespacedId Condition)
{
    public NamespacedId First { get; } = First;
    public TextRef Title { get; } = Title;
    public NamespacedId Condition { get; } = Condition;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct StoryNodeSpec(
    NamespacedId Speaker,
    TextRef Line,
    IReadOnlyList<Choice> Options,
    NamespacedId? Effect
)
{
    public NamespacedId Speaker { get; } = Speaker;
    public TextRef Line { get; } = Line;
    public IReadOnlyList<Choice> Options { get; } = SnapshotList.Copy(Options);
    public NamespacedId? Effect { get; } = Effect;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct BranchInput(
    NamespacedId Node,
    NamespacedId Selected,
    IReadOnlyList<NamespacedId> Allowed
)
{
    public NamespacedId Node { get; } = Node;
    public NamespacedId Selected { get; } = Selected;
    public IReadOnlyList<NamespacedId> Allowed { get; } = SnapshotList.Copy(Allowed);
}

/// <summary>
/// Registers narrative story graphs and nodes, and decorates story branch transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom story arcs and branching outcomes without mutating
/// private narrative tables.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StoriesAdapter</c>. Compiles frozen story graphs at
/// profile attach, validates branch targets against <see cref="BranchInput.Allowed"/>, and emits
/// node entry notifications without exposing native dialogue controllers.</para>
/// </remarks>
public interface IStories
{
    /// <summary>Registry of story root definitions.</summary>
    IContentRegistry<StorySpec> Stories { get; }

    /// <summary>Registry of story node definitions.</summary>
    IContentRegistry<StoryNodeSpec> Nodes { get; }

    /// <summary>Decorates branch selection between story nodes.</summary>
    IDecorators<BranchInput, NamespacedId> Branch { get; }

    /// <summary>Emitted when a story node is entered.</summary>
    IEventSource<Change> Entered { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SpeakerSpec(TextRef Name, Asset Portrait, NamespacedId Voice)
{
    public TextRef Name { get; } = Name;
    public Asset Portrait { get; } = Portrait;
    public NamespacedId Voice { get; } = Voice;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LineSpec(
    NamespacedId Speaker,
    TextRef Text,
    NamespacedId? Expression,
    NamespacedId? Clip
)
{
    public NamespacedId Speaker { get; } = Speaker;
    public TextRef Text { get; } = Text;
    public NamespacedId? Expression { get; } = Expression;
    public NamespacedId? Clip { get; } = Clip;
}

/// <summary>
/// Registers dialogue speakers and lines, and observes dialogue start and active state.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Contributes custom NPC speakers, portraits, and dialogue lines
/// without patching <c>DialogueScreen</c> directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DialoguesAdapter</c>. Binds speaker assets and line
/// definitions once per profile and gates dialogue startup via a single owner-guarded gateway.</para>
/// </remarks>
public interface IDialogues
{
    /// <summary>Registry of dialogue speaker profiles.</summary>
    IContentRegistry<SpeakerSpec> Speakers { get; }

    /// <summary>Registry of authored dialogue lines.</summary>
    IContentRegistry<LineSpec> Lines { get; }

    /// <summary>Cancellable event emitted before a dialogue sequence opens.</summary>
    IEventSource<Intent> Starting { get; }

    /// <summary>Queries the active dialogue identifier in the current world.</summary>
    IQuery<WorldKey, NamespacedId> Current { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RouteSpec(NamespacedId Speaker, NamespacedId Story, int RequiredBond)
{
    public NamespacedId Speaker { get; } = Speaker;
    public NamespacedId Story { get; } = Story;
    public int RequiredBond { get; } = RequiredBond;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct GiftInput(NamespacedId Speaker, Item Gift, int Bond)
{
    public NamespacedId Speaker { get; } = Speaker;
    public Item Gift { get; } = Gift;
    public int Bond { get; } = Bond;
}

/// <summary>
/// Registers character romance routes, queries bond levels, and decorates gift affinity gains.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom bond progression routes and gift reactions without
/// mutating private relationship state.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.RomancesAdapter</c>. Projects frozen routes into the
/// relationship controller at attach and evaluates gift bond deltas through typed pipelines.</para>
/// </remarks>
public interface IRomances
{
    /// <summary>Registry of romance route unlock specifications.</summary>
    IContentRegistry<RouteSpec> Routes { get; }

    /// <summary>Queries current bond level for a speaker ID.</summary>
    IQuery<NamespacedId, int> Bond { get; }

    /// <summary>Decorates bond point gain when gifting an item.</summary>
    IDecorators<GiftInput, int> Gift { get; }

    /// <summary>Emitted when a romance route advances.</summary>
    IEventSource<Change> Progress { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ClipSpec(Asset Rig, Asset Animation, NamespacedId? Cue, float Seconds)
{
    public Asset Rig { get; } = Rig;
    public Asset Animation { get; } = Animation;
    public NamespacedId? Cue { get; } = Cue;
    public float Seconds { get; } = Seconds;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ClipRequest(NamespacedId Clip, Handle Viewer)
{
    public NamespacedId Clip { get; } = Clip;
    public Handle Viewer { get; } = Viewer;
}

/// <summary>
/// Registers rigged animation cinematics and dispatches playback commands.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Plays scripted rig/animation cutscenes (distinct from decoded
/// video streams served by <see cref="Presentation.IMediaPlayback"/>).</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CinematicsAdapter</c>. Validates viewer handle
/// generation before starting playback, manages teardown on world detach, and emits
/// <see cref="Finished"/> once playback settles.</para>
/// </remarks>
public interface ICinematics
{
    /// <summary>Registry of rigged cinematic clips.</summary>
    IContentRegistry<ClipSpec> Clips { get; }

    /// <summary>Submits a cinematic playback command.</summary>
    ICommand<ClipRequest> Play { get; }

    /// <summary>Emitted when a cinematic playback completes.</summary>
    IEventSource<Change> Finished { get; }
}
