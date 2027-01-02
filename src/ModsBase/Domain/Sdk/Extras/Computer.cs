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

/// <summary>
/// Registers playable PC visual-novel games and scene graphs and decorates scene branching.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom playable PC titles and interactive scenes without
/// mutating private PC runtime catalogs.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PcLibraryAdapter</c>. Compiles frozen game and scene
/// registrations once at profile attach and validates branch targets against declared choices.</para>
/// </remarks>
public interface IPcLibraryCatalog
{
    /// <summary>Registry of playable PC game definitions.</summary>
    IContentRegistry<GameSpec> Games { get; }

    /// <summary>Registry of playable PC scene node definitions.</summary>
    IContentRegistry<SceneSpec> Scenes { get; }

    /// <summary>Decorates next-node branch selection inside a PC game scene.</summary>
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

/// <summary>
/// Registers embedded PC mini-games, routes player input, queries frames, and emits completion events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Hosts self-contained mini-games inside the in-world PC without
/// raw UI Toolkit tree surgery.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.MiniGamesAdapter</c>. Validates session handle generation
/// on input and frame queries and releases session resources atomically on screen close.</para>
/// </remarks>
public interface IMiniGames
{
    /// <summary>Registry of mini-game specifications.</summary>
    IContentRegistry<MiniSpec> Games { get; }

    /// <summary>Submits a player input action to an active mini-game session.</summary>
    ICommand<MiniInput> Input { get; }

    /// <summary>Queries the current immutable frame snapshot for a session handle.</summary>
    IQuery<Handle, MiniFrame> Frame { get; }

    /// <summary>Emitted when a mini-game session finishes.</summary>
    IEventSource<Change> Finished { get; }
}

/// <summary>
/// Queries installed PC library titles, launches sessions, and observes PC game save slots.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Launches and tracks in-world PC game sessions cleanly alongside
/// custom PC apps.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PcGameSessionsAdapter</c>. Coordinates launches through
/// the screen and PC desktop gateways and tracks slot identities per world generation.</para>
/// </remarks>
public interface IPcGameSessions
{
    /// <summary>Queries game IDs available in the player's PC library.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Library { get; }

    /// <summary>Launches a registered PC game by identifier.</summary>
    ICommand<NamespacedId> Launch { get; }

    /// <summary>Emitted when a PC game session saves state.</summary>
    IEventSource<Change> Saved { get; }

    /// <summary>Queries the active save slot ID of a PC session handle.</summary>
    IQuery<Handle, NamespacedId> Slot { get; }
}
