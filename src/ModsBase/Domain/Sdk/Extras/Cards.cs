using System.Collections.Generic;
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

public interface ICardCatalog
{
    IContentRegistry<SetSpec> Sets { get; }
    IContentRegistry<CardSpec> Cards { get; }
    IContentRegistry<PackSpec> Packs { get; }
    IDecorators<PackSpec, IReadOnlyList<Weight>> Pull { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TradeInput(Item Offered, Item Requested, int ValueYen)
{
    public Item Offered { get; } = Offered;
    public Item Requested { get; } = Requested;
    public int ValueYen { get; } = ValueYen;
}

public interface ICardInventory
{
    IQuery<WorldKey, IReadOnlyList<Item>> Inventory { get; }
    IEventSource<Intent> Opening { get; }
    IEventSource<Change> Pulled { get; }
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

public interface IDecks
{
    IContentRegistry<DeckSpec> Decks { get; }
    IContentRegistry<OpponentSpec> Opponents { get; }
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

public interface IDuels
{
    IQuery<Handle, MatchView> Match { get; }
    IDecorators<MatchView, NamespacedId> Decide { get; }
    IEventSource<Intent> Move { get; }
    IEventSource<Change> Resolved { get; }
}
