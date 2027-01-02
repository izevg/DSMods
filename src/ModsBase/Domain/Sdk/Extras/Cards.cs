using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Extras;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SetSpec(TextRef Title, Asset Icon, IReadOnlyList<NamespacedId> Cards)
{
    public TextRef Title { get; } = Title;
    public Asset Icon { get; } = Icon;
    public IReadOnlyList<NamespacedId> Cards { get; } = SnapshotList.Copy(Cards);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CardSpec(
    NamespacedId Set,
    TextRef Name,
    Asset Art,
    NamespacedId Rarity,
    int ValueYen
)
{
    public NamespacedId Set { get; } = Set;
    public TextRef Name { get; } = Name;
    public Asset Art { get; } = Art;
    public NamespacedId Rarity { get; } = Rarity;
    public int ValueYen { get; } = ValueYen;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PackSpec(NamespacedId Set, int Count, IReadOnlyList<Weight> Weights)
{
    public NamespacedId Set { get; } = Set;
    public int Count { get; } = Count;
    public IReadOnlyList<Weight> Weights { get; } = SnapshotList.Copy(Weights);
}

/// <summary>
/// Lookup key identifying a trading card face/back variant for artwork resolution (B14).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CardKey(NamespacedId Set, NamespacedId Card, int Version, bool Foil)
{
    public NamespacedId Set { get; } = Set;
    public NamespacedId Card { get; } = Card;
    public int Version { get; } = Version;
    public bool Foil { get; } = Foil;
}

/// <summary>
/// Decorated card artwork plan returning front/back assets and optional surface recipe (B14).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CardArtPlan(Asset Front, Asset? Back, NamespacedId? SurfaceRecipe)
{
    public Asset Front { get; } = Front;
    public Asset? Back { get; } = Back;
    public NamespacedId? SurfaceRecipe { get; } = SurfaceRecipe;
}

/// <summary>
/// Command payload requesting preloading or cache refresh of a card set revision (B14).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SetRevision(NamespacedId Set, long Revision, bool IncludeSingles)
{
    public NamespacedId Set { get; } = Set;
    public long Revision { get; } = Revision;
    public bool IncludeSingles { get; } = IncludeSingles;
}

/// <summary>
/// Registers TCG sets, cards, and packs, decorates pull tables and card artwork, and preloads set assets.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>TcgSet.Load</c>/<c>LoadShipped</c>,
/// <c>TcgLibrary.Get</c>/<c>Preload</c>, <c>TcgCard.Make</c>/<c>Apply</c>, and
/// <c>ShopWorld.SpawnProduct</c> for custom TCG sets, singles, and card front/back art.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CardsAdapter</c>. Maps set/card/version/foil keys to
/// front and back assets, maintains typed indices for <c>TcgSet.byId</c>, <c>TcgDuelCards.cache</c>,
/// singles, and library entries, updates at product enable or spawn, routes back textures through
/// <see cref="Engine.ISurfaceStyles"/>, and retires old art only after active consumers release it.</para>
/// </remarks>
public interface ICardCatalog
{
    /// <summary>Registry of trading card sets.</summary>
    IContentRegistry<SetSpec> Sets { get; }

    /// <summary>Registry of trading card definitions.</summary>
    IContentRegistry<CardSpec> Cards { get; }

    /// <summary>Registry of booster pack configurations.</summary>
    IContentRegistry<PackSpec> Packs { get; }

    /// <summary>Decorates booster pack pull weights.</summary>
    IDecorators<PackSpec, IReadOnlyList<Weight>> Pull { get; }

    /// <summary>Decorates front/back artwork and surface resolution for a card key (B14).</summary>
    IDecorators<CardKey, CardArtPlan> ResolveArt { get; }

    /// <summary>Requests preloading or revision refresh for a card set's artwork (B14).</summary>
    ICommand<SetRevision> Preload { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TradeInput(Item Offered, Item Requested, int ValueYen)
{
    public Item Offered { get; } = Offered;
    public Item Requested { get; } = Requested;
    public int ValueYen { get; } = ValueYen;
}

/// <summary>
/// Queries the player's collected trading cards, observes pack openings and pulls, and decorates trades.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Enables binder analytics, pack-opening hooks, and trade valuation
/// modifiers without reflecting into private <c>TcgBinder</c> storage.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CardCollectionAdapter</c>. Exposes revisioned collection
/// snapshots per world epoch, brackets pack opening via cancellable <see cref="Opening"/> intents,
/// and emits immutable pull notifications.</para>
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "Represents a player's trading-card collection port aligned with SDK specification S:480."
)]
public interface ICardCollection
{
    /// <summary>Queries the player's owned trading card items.</summary>
    IQuery<WorldKey, IReadOnlyList<Item>> Inventory { get; }

    /// <summary>Cancellable event emitted before a booster pack is opened.</summary>
    IEventSource<Intent> Opening { get; }

    /// <summary>Emitted after cards are pulled into the collection.</summary>
    IEventSource<Change> Pulled { get; }

    /// <summary>Decorates the yen valuation of a card trade.</summary>
    IDecorators<TradeInput, int> Trade { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct DeckSpec(TextRef Title, IReadOnlyList<Item> Cards)
{
    public TextRef Title { get; } = Title;
    public IReadOnlyList<Item> Cards { get; } = SnapshotList.Copy(Cards);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct OpponentSpec(TextRef Name, NamespacedId Deck, NamespacedId Ai)
{
    public TextRef Name { get; } = Name;
    public NamespacedId Deck { get; } = Deck;
    public NamespacedId Ai { get; } = Ai;
}

/// <summary>
/// Registers TCG duel decks and AI opponents and queries an actor's equipped deck.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom prebuilt decks and duel challengers without patching
/// native deck builders.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DecksAdapter</c>. Projects frozen deck and opponent specs
/// once at profile attach and validates card references against <see cref="ICardCatalog"/>.</para>
/// </remarks>
public interface IDecks
{
    /// <summary>Registry of deck specifications.</summary>
    IContentRegistry<DeckSpec> Decks { get; }

    /// <summary>Registry of duel opponent specifications.</summary>
    IContentRegistry<OpponentSpec> Opponents { get; }

    /// <summary>Queries the active deck ID for an actor handle.</summary>
    IQuery<Handle, NamespacedId> Current { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MatchView(
    Handle Match,
    NamespacedId Phase,
    NamespacedId Side,
    IReadOnlyList<NamespacedId> LegalMoves
)
{
    public Handle Match { get; } = Match;
    public NamespacedId Phase { get; } = Phase;
    public NamespacedId Side { get; } = Side;
    public IReadOnlyList<NamespacedId> LegalMoves { get; } = SnapshotList.Copy(LegalMoves);
}

/// <summary>
/// Queries active TCG duel match state, decorates AI/move selection, and observes match resolution.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Enables custom duel AI strategies and match telemetry without
/// inspecting private duel engine loops.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DuelsAdapter</c>. Snapshots legal move sets per turn,
/// enforces legal-move membership on <see cref="Decide"/> outputs, and emits resolution events cleanly.</para>
/// </remarks>
public interface IDuels
{
    /// <summary>Queries the current state of an active duel match handle.</summary>
    IQuery<Handle, MatchView> Match { get; }

    /// <summary>Decorates move selection from the legal moves of a match.</summary>
    IDecorators<MatchView, NamespacedId> Decide { get; }

    /// <summary>Cancellable event emitted before a duel move executes.</summary>
    IEventSource<Intent> Move { get; }

    /// <summary>Emitted when a duel match resolves.</summary>
    IEventSource<Change> Resolved { get; }
}
