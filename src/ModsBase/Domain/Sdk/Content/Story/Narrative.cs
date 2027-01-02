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

public interface IStories
{
    IContentRegistry<StorySpec> Stories { get; }
    IContentRegistry<StoryNodeSpec> Nodes { get; }
    IDecorators<BranchInput, NamespacedId> Branch { get; }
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

public interface IDialogues
{
    IContentRegistry<SpeakerSpec> Speakers { get; }
    IContentRegistry<LineSpec> Lines { get; }
    IEventSource<Intent> Starting { get; }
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

public interface IRomances
{
    IContentRegistry<RouteSpec> Routes { get; }
    IQuery<NamespacedId, int> Bond { get; }
    IDecorators<GiftInput, int> Gift { get; }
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

public interface ICinematics
{
    IContentRegistry<ClipSpec> Clips { get; }
    ICommand<ClipRequest> Play { get; }
    IEventSource<Change> Finished { get; }
}
