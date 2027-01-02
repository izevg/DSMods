using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;

internal sealed class CardsDefaults : ICardCatalog, ICardInventory, IDecks, IDuels
{
    private static readonly CardsDefaults Instance = new();

    private CardsDefaults() { }

    IContentRegistry<SetSpec> ICardCatalog.Sets => Unavailable.Registry<SetSpec>();
    IContentRegistry<CardSpec> ICardCatalog.Cards => Unavailable.Registry<CardSpec>();
    IContentRegistry<PackSpec> ICardCatalog.Packs => Unavailable.Registry<PackSpec>();
    IDecorators<PackSpec, IReadOnlyList<Weight>> ICardCatalog.Pull =>
        Unavailable.Decorators<PackSpec, IReadOnlyList<Weight>>();

    IQuery<WorldKey, IReadOnlyList<Item>> ICardInventory.Inventory =>
        Unavailable.Query<WorldKey, IReadOnlyList<Item>>();
    IEventSource<Intent> ICardInventory.Opening => Unavailable.Events<Intent>();
    IEventSource<Change> ICardInventory.Pulled => Unavailable.Events<Change>();
    IDecorators<TradeInput, int> ICardInventory.Trade => Unavailable.Decorators<TradeInput, int>();

    IContentRegistry<DeckSpec> IDecks.Decks => Unavailable.Registry<DeckSpec>();
    IContentRegistry<OpponentSpec> IDecks.Opponents => Unavailable.Registry<OpponentSpec>();
    IQuery<Handle, NamespacedId> IDecks.Current => Unavailable.Query<Handle, NamespacedId>();

    IQuery<Handle, MatchView> IDuels.Match => Unavailable.Query<Handle, MatchView>();
    IDecorators<MatchView, NamespacedId> IDuels.Decide =>
        Unavailable.Decorators<MatchView, NamespacedId>();
    IEventSource<Intent> IDuels.Move => Unavailable.Events<Intent>();
    IEventSource<Change> IDuels.Resolved => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ICardCatalog>("cardcatalog", Instance);
        services.RegisterDefault<ICardInventory>("cardinventory", Instance);
        services.RegisterDefault<IDecks>("decks", Instance);
        services.RegisterDefault<IDuels>("duels", Instance);
    }
}
