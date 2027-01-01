using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisibilityUi;

public sealed class PriceySinglesTests
{
    [Fact]
    public void CountTodayCountsQualifyingLinesEvenWhenTheyShareAReceipt()
    {
        (int Day, int Receipt, bool PriceySingle)[] sales =
        [
            (5, 10, true),
            (5, 10, true),
            (5, 10, false),
            (5, 11, true),
            (4, 9, true),
            (6, 12, true),
        ];

        int count = PriceySingles.CountToday(
            sales,
            5,
            static sale => sale.Day,
            static sale => sale.PriceySingle
        );

        Assert.Equal(3, count);
    }

    [Fact]
    public void CountTodayReturnsZeroForAnEmptyHistory()
    {
        (int Day, bool PriceySingle)[] sales = [];

        int count = PriceySingles.CountToday(
            sales,
            1,
            static sale => sale.Day,
            static sale => sale.PriceySingle
        );

        Assert.Equal(0, count);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void CollectorAppealClosesAtTheThirdPriceySingle(int soldToday, bool expectedOpen)
    {
        bool isOpen = PriceySingles.IsOpen(soldToday);

        Assert.Equal(expectedOpen, isOpen);
    }
}
