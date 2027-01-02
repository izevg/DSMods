using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ICardCatalog"/> (B14),
/// <see cref="ICardCollection"/>, <see cref="IDecks"/>, and <see cref="IDuels"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CardsAdapter</c> (binding <c>TcgSet.byId</c>,
/// <c>TcgDuelCards.cache</c>, singles, and front/back art resolution through
/// <see cref="Domain.Sdk.Engine.ISurfaceStyles"/>), <c>CardCollectionAdapter</c>,
/// <c>DecksAdapter</c>, and <c>DuelsAdapter</c>.
/// </remarks>
internal sealed class CardsDefaults : ICardCatalog, ICardCollection, IDecks, IDuels
{
    private static readonly CardsDefaults Instance = new();

    private CardsDefaults() { }

    IContentRegistry<SetSpec> ICardCatalog.Sets => Unavailable.Registry<SetSpec>();
    IContentRegistry<CardSpec> ICardCatalog.Cards => Unavailable.Registry<CardSpec>();
    IContentRegistry<PackSpec> ICardCatalog.Packs => Unavailable.Registry<PackSpec>();
    IDecorators<PackSpec, IReadOnlyList<Weight>> ICardCatalog.Pull =>
        Unavailable.Decorators<PackSpec, IReadOnlyList<Weight>>();
    IDecorators<CardKey, CardArtPlan> ICardCatalog.ResolveArt =>
        Unavailable.Decorators<CardKey, CardArtPlan>();
    ICommand<SetRevision> ICardCatalog.Preload => Unavailable.Command<SetRevision>();

    IQuery<WorldKey, IReadOnlyList<Item>> ICardCollection.Inventory =>
        Unavailable.Query<WorldKey, IReadOnlyList<Item>>();
    IEventSource<Intent> ICardCollection.Opening => Unavailable.Events<Intent>();
    IEventSource<Change> ICardCollection.Pulled => Unavailable.Events<Change>();
    IDecorators<TradeInput, int> ICardCollection.Trade => Unavailable.Decorators<TradeInput, int>();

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
        services.RegisterDefault<ICardCollection>("cardcollection", Instance);
        services.RegisterDefault<IDecks>("decks", Instance);
        services.RegisterDefault<IDuels>("duels", Instance);
    }
}
