using System;
using System.Globalization;
using System.Linq;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using Hshop.Tcg;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class OpeningContractTests
{
    [Fact]
    public void SecondPullFaultRestoresOriginalHistoryAndExactPromoEntry()
    {
        var collection = new TcgCollection();
        TcgPull[] cards =
        [
            new(new TcgCardDef { id = "opening_a" }, false),
            new(new TcgCardDef { id = "opening_b" }, false),
        ];
        string[] recent = Enumerable
            .Range(0, 30)
            .Select(i => i.ToString(CultureInfo.InvariantCulture))
            .ToArray();
        collection.recent.AddRange(recent);
        collection.GivePromo("test", 1);
        TcgCollection.Entry original = Assert.Single(collection.promoPacks);
        var reservation = new PromoDebit(collection, "test");
        var journal = new CreditJournal(collection, cards);
        Func<string, int>? previous = TcgCollection.InCases;

        try
        {
            TcgCollection.InCases = key =>
                string.Equals(key, cards[1].Key, StringComparison.Ordinal)
                    ? throw new InvalidOperationException("second pull")
                    : 0;
            Assert.True(reservation.TryReserve());
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                collection.AddPulls(cards)
            );
            Assert.Equal("second pull", error.Message);
            Assert.Equal(cards[0].Key, Assert.Single(collection.fresh));
            journal.RollBack();
            reservation.Refund();
        }
        finally
        {
            TcgCollection.InCases = previous;
        }

        Assert.Same(original, Assert.Single(collection.promoPacks));
        Assert.Equal(1, collection.Promo("test"));
        Assert.Empty(collection.owned);
        Assert.Empty(collection.fresh);
        Assert.Equal(recent, collection.recent);
        Assert.Equal(0, collection.packsOpened);
    }

    [Fact]
    public void ExactCreditIncludesEveryPullAndOneOpenedPack()
    {
        var collection = new TcgCollection();
        var card = new TcgCardDef { id = "opening_a" };
        TcgPull[] cards = [new(card, false), new(card, false)];
        var journal = new CreditJournal(collection, cards);

        collection.AddPulls(cards);

        Assert.True(journal.HasExactCredit());
        Assert.Equal(2, collection.Count(cards[0].Key));
        Assert.Single(collection.fresh);
        Assert.Equal(1, collection.packsOpened);
    }

    [Fact]
    public void MissingFreshnessInvalidatesRepeatedKeyCreditAndCanBeReconciled()
    {
        var collection = new TcgCollection();
        var pull = new TcgPull(new TcgCardDef { id = "fresh-card" }, false);
        TcgPull[] cards = [pull, pull];
        var journal = new CreditJournal(collection, cards);
        collection.AddPulls(cards);
        collection.fresh.Clear();

        Assert.False(journal.HasExactCredit());
        journal.RollBack();

        Assert.Empty(collection.owned);
        Assert.Empty(collection.fresh);
        Assert.Empty(collection.recent);
        Assert.Equal(0, collection.packsOpened);
    }

    [Fact]
    public void RollbackRemovesOnlyOurCreditAfterForeignOwnedAndFreshEdits()
    {
        var collection = new TcgCollection();
        var first = new TcgCollection.Entry { key = "first", count = 2 };
        var second = new TcgCollection.Entry { key = "second", count = 3 };
        collection.owned.AddRange([first, second]);
        var pull = new TcgPull(new TcgCardDef { id = "new-card" }, false);
        TcgPull[] cards = [pull, pull];
        var journal = new CreditJournal(collection, cards);
        collection.AddPulls(cards);
        collection.owned.RemoveAt(0);
        collection.owned.Add(first);
        collection.fresh.Add("independent-fresh");

        Assert.False(journal.HasExactCredit());
        journal.RollBack();

        Assert.Equal([second, first], collection.owned);
        Assert.Equal("independent-fresh", Assert.Single(collection.fresh));
        Assert.Equal(0, collection.Count(pull.Key));
        Assert.Equal(0, collection.packsOpened);
    }
}
