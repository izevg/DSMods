using System;
using Hshop.Tcg;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class OpeningDispatchTests
{
    [Theory]
    [InlineData(true, nameof(OpeningDispatchFixture.ReplaceSource))]
    [InlineData(false, nameof(OpeningDispatchFixture.ReplaceSource))]
    [InlineData(true, nameof(OpeningDispatchFixture.ReplaceSet))]
    [InlineData(false, nameof(OpeningDispatchFixture.ReplaceSet))]
    public void SubstitutedReservedStartCannotCreditOrHandOffUi(bool foreignFirst, string argument)
    {
        using var fixture = new OpeningDispatchFixture(foreignFirst, argument);
        fixture.EnableOpening();
        int notifications = 0;
        fixture.Tcg.Changed += () => notifications++;

        bool opened = fixture.Open();

        Assert.False(opened);
        Assert.Equal(1, fixture.Collection.Promo(fixture.Set.id));
        Assert.Equal(0, fixture.Collection.packsOpened);
        Assert.Empty(fixture.Collection.owned);
        Assert.Equal(0, notifications);
        Assert.Equal(0, fixture.BeginCalls);
        Assert.Equal(0, fixture.WaitCalls);
        Assert.False(fixture.Shop.Modal);
        Assert.Equal(CursorLockMode.Locked, fixture.Cursor);
    }

    [Fact]
    public void IndependentStartKeepsNativeCreditWithoutDebitingPromo()
    {
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();

        bool opened = fixture.StartIndependent();

        Assert.True(opened);
        Assert.Equal(1, fixture.Collection.Promo(fixture.Set.id));
        Assert.Equal(1, fixture.Collection.packsOpened);
        Assert.Equal(1, fixture.BeginCalls);
        Assert.Equal(1, fixture.WaitCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectStartFromAPrefixCannotConsumeTheOuterReservation(bool foreignFirst)
    {
        using var fixture = new OpeningDispatchFixture(
            foreignFirst,
            nameof(OpeningDispatchFixture.StartNested)
        );
        fixture.EnableOpening();

        bool opened = fixture.Open();

        Assert.False(fixture.NestedStart);
        Assert.True(opened);
        Assert.Equal(0, fixture.Collection.Promo(fixture.Set.id));
        Assert.Equal(1, fixture.Collection.packsOpened);
        Assert.Equal(1, fixture.BeginCalls);
        Assert.Equal(1, fixture.WaitCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShippingOpenPromoCreditsOnceAndRejectsNestedOpeningBeforeDebitingAgain(
        bool foreignFirst
    )
    {
        using var fixture = new OpeningDispatchFixture(foreignFirst);
        fixture.EnableOpening();
        fixture.Collection.GivePromo(fixture.Set.id, 1);
        int notifications = 0;
        bool? reentry = null;
        fixture.Tcg.Changed += () =>
        {
            notifications++;
            reentry = fixture.Open();
        };

        bool opened = fixture.Open();

        Assert.True(opened);
        Assert.False(reentry);
        Assert.Equal(1, notifications);
        Assert.Equal(1, fixture.BeginCalls);
        Assert.Equal(1, fixture.WaitCalls);
        Assert.Equal(1, fixture.Collection.packsOpened);
        Assert.Equal(1, fixture.Collection.Promo(fixture.Set.id));
        Assert.Equal(2, fixture.Collection.fresh.Count);
        Assert.True(fixture.Shop.Modal);
    }

    [Theory]
    [InlineData("__missing_set__")]
    [InlineData("")]
    [InlineData(null)]
    public void ShippingOpenPromoPreservesCreditForAnUnavailableSet(string? setId)
    {
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();
        fixture.Collection.packsOpened = 3;
        fixture.Collection.GivePromo(setId!, 1);
        if (setId is not null)
        {
            // Model a missing resource without calling the Unity player.
            TcgSet.cache.Add(setId, null!);
        }

        try
        {
            Assert.False(fixture.OpenPromo(setId));

            Assert.Equal(3, fixture.Collection.packsOpened);
            Assert.Equal(1, fixture.Collection.Promo(setId!));
        }
        finally
        {
            if (setId is not null)
            {
                TcgSet.cache.Remove(setId);
            }
        }
    }

    [Fact]
    public void ShippingOpenPromoDispatchesALoadedForeignSetToItsProvider()
    {
        const string setId = "__provider_set__";
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();
        fixture.AcceptProviderStart();
        fixture.Collection.GivePromo(setId, 1);
        TcgSet.cache.Add(setId, new TcgSet { id = setId });

        try
        {
            Assert.True(fixture.OpenPromo(setId));

            Assert.Equal(0, fixture.Collection.Promo(setId));
            Assert.Equal(0, fixture.Collection.packsOpened);
        }
        finally
        {
            TcgSet.cache.Remove(setId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedVisualBeginAndForeignVetoPreservePromoBalance(bool veto)
    {
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();
        if (veto)
        {
            fixture.VetoStart();
        }
        else
        {
            fixture.RejectBegin = true;
        }

        bool opened = fixture.Open();

        Assert.False(opened);
        Assert.Equal(veto ? 0 : 1, fixture.BeginCalls);
        Assert.Equal(0, fixture.WaitCalls);
        Assert.Equal(0, fixture.Collection.packsOpened);
        Assert.Equal(1, fixture.Collection.Promo(fixture.Set.id));
        Assert.Empty(fixture.Collection.owned);
        Assert.False(fixture.Shop.Modal);
        Assert.Equal(CursorLockMode.Locked, fixture.Cursor);
    }

    [Fact]
    public void FaultOnSecondPullThroughShippingOpeningRevertsCardsAndRefundsPromo()
    {
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();
        TcgCollection.InCases = _ =>
            fixture.Collection.owned.Count == 0
                ? 0
                : throw new InvalidOperationException("second pull");
        TcgCollection.Entry promo = Assert.Single(fixture.Collection.promoPacks);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            fixture.Open()
        );

        Assert.Equal("second pull", error.Message);
        Assert.Same(promo, Assert.Single(fixture.Collection.promoPacks));
        Assert.Equal(1, fixture.Collection.Promo(fixture.Set.id));
        Assert.Empty(fixture.Collection.owned);
        Assert.Empty(fixture.Collection.recent);
        Assert.Empty(fixture.Collection.fresh);
        Assert.Equal(0, fixture.Collection.packsOpened);
        Assert.Null(fixture.Active);
        Assert.False(fixture.Shop.Modal);
    }

    [Fact]
    public void ThrowingChangedObserverLeavesTheCommittedCardsAndClosesOwnedUi()
    {
        using var fixture = new OpeningDispatchFixture();
        fixture.EnableOpening();
        fixture.Tcg.Changed += static () => throw new InvalidOperationException("observer");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            fixture.Open()
        );

        Assert.Equal("observer", error.Message);
        Assert.Equal(1, fixture.Collection.packsOpened);
        Assert.Equal(2, fixture.Collection.owned.Count);
        Assert.Equal(0, fixture.Collection.Promo(fixture.Set.id));
        Assert.Equal(0, fixture.WaitCalls);
        Assert.Null(fixture.Active);
        Assert.False(fixture.Shop.Modal);
        Assert.Equal(CursorLockMode.Locked, fixture.Cursor);
    }
}
