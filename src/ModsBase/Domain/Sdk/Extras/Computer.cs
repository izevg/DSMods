using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Extras;

[StructLayout(LayoutKind.Auto)]
public readonly record struct GameSpec(
    TextRef Title,
    Asset Cover,
    NamespacedId FirstNode,
    NamespacedId? MiniGame
)
{
    public TextRef Title { get; } = Title;
    public Asset Cover { get; } = Cover;
    public NamespacedId FirstNode { get; } = FirstNode;
    public NamespacedId? MiniGame { get; } = MiniGame;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SceneSpec(
    NamespacedId Node,
    TextRef Line,
    IReadOnlyList<Choice> Choices
)
{
    public NamespacedId Node { get; } = Node;
    public TextRef Line { get; } = Line;
    public IReadOnlyList<Choice> Choices { get; } = SnapshotList.Copy(Choices);
}

public interface IPcLibraryCatalog
{
    IContentRegistry<GameSpec> Games { get; }
    IContentRegistry<SceneSpec> Scenes { get; }
    IDecorators<SceneSpec, NamespacedId> Branch { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MiniSpec(TextRef Title, NamespacedId LogicService, NamespacedId View)
{
    public TextRef Title { get; } = Title;
    public NamespacedId LogicService { get; } = LogicService;
    public NamespacedId View { get; } = View;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MiniInput(Handle Session, NamespacedId Action, Vector2 Point)
{
    public Handle Session { get; } = Session;
    public NamespacedId Action { get; } = Action;
    public Vector2 Point { get; } = Point;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MiniFrame(long Tick, int Score, IReadOnlyList<NamespacedId> Tiles)
{
    public long Tick { get; } = Tick;
    public int Score { get; } = Score;
    public IReadOnlyList<NamespacedId> Tiles { get; } = SnapshotList.Copy(Tiles);
}

public interface IMiniGames
{
    IContentRegistry<MiniSpec> Games { get; }
    ICommand<MiniInput> Input { get; }
    IQuery<Handle, MiniFrame> Frame { get; }
    IEventSource<Change> Finished { get; }
}

public interface IPcGameSessions
{
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Library { get; }
    ICommand<NamespacedId> Launch { get; }
    IEventSource<Change> Saved { get; }
    IQuery<Handle, NamespacedId> Slot { get; }
}
