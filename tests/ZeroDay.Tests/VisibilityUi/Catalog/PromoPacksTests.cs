using System;
using System.Collections.Generic;
using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisibilityUi;

public sealed class PromoPacksTests
{
    [Fact]
    public void AnEmptyBalanceSkipsOpeningAndRemainsEmpty()
    {
        var balance = new PromoBalance([]);

        bool opened = PromoPacks.Open(balance.Take, balance.Credit, balance.Refund);

        Assert.False(opened);
        Assert.Equal(0, balance.Promos);
        Assert.Equal(0, balance.CreditedPacks);
    }

    [Fact]
    public void DeclinedOpeningReturnsTheReservedPromo()
    {
        var balance = new PromoBalance([1]);

        bool opened = PromoPacks.Open(balance.Take, PromoBalance.Decline, balance.Refund);

        Assert.False(opened);
        Assert.Equal(1, balance.Promos);
        Assert.Equal(0, balance.CreditedPacks);
    }

    [Fact]
    public void SuccessfulOpeningTradesExactlyOnePromoForCardCredit()
    {
        var balance = new PromoBalance([1, 1]);

        bool opened = PromoPacks.Open(balance.Take, balance.Credit, balance.Refund);

        Assert.True(opened);
        Assert.Equal(1, balance.Promos);
        Assert.Equal(1, balance.CreditedPacks);
    }

    [Fact]
    public void ExceptionBeforeCardCreditRestoresThePromoBalance()
    {
        var balance = new PromoBalance([1]);
        var failure = new InvalidOperationException("Opening failed before credit.");

        Exception? thrown = Record.Exception(() =>
            PromoPacks.Open(balance.Take, _ => throw failure, balance.Refund)
        );

        Assert.Same(failure, thrown);
        Assert.Equal(1, balance.Promos);
        Assert.Equal(0, balance.CreditedPacks);
    }

    [Fact]
    public void ExceptionAfterCardCreditLeavesThePromoSpent()
    {
        var balance = new PromoBalance([1]);
        var failure = new InvalidOperationException("Opening failed after credit.");

        Exception? thrown = Record.Exception(() =>
            PromoPacks.Open(
                balance.Take,
                markCredited =>
                {
                    balance.Credit(markCredited);
                    throw failure;
                },
                balance.Refund
            )
        );

        Assert.Same(failure, thrown);
        Assert.Equal(0, balance.Promos);
        Assert.Equal(1, balance.CreditedPacks);
    }

    private sealed class PromoBalance(IEnumerable<byte> promos)
    {
        private readonly Queue<byte> _promos = new(promos);

        internal int Promos => _promos.Count;
        internal int CreditedPacks { get; private set; }

        internal bool Take() => _promos.TryDequeue(out _);

        internal void Refund() => _promos.Enqueue(1);

        internal bool Credit(Action markCredited)
        {
            CreditedPacks++;
            markCredited();
            return true;
        }

        internal static bool Decline(Action _) => false;
    }
}
