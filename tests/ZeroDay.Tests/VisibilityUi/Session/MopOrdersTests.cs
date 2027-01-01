using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisibilityUi;

public sealed class MopOrdersTests
{
    [Theory]
    [InlineData("mop", null, true)]
    [InlineData(null, "mop", true)]
    [InlineData("mop", "mop", true)]
    [InlineData("shelf", "shelf", false)]
    [InlineData("MOP", "mop-head", false)]
    [InlineData(null, null, false)]
    public void FindsAnExactMopIdInEitherPaidOrderSource(
        string? boxedFixture,
        string? pendingOrder,
        bool expectedConflict
    )
    {
        string?[] fixtures = ["till", boxedFixture];
        string?[] orders = [pendingOrder, "robot"];

        bool conflict = MopOrders.HasPendingMop(fixtures, orders);

        Assert.Equal(expectedConflict, conflict);
    }

    [Fact]
    public void EmptyOrderListsAllowAMop()
    {
        string[] fixtures = [];
        string[] orders = [];

        bool conflict = MopOrders.HasPendingMop(fixtures, orders);

        Assert.False(conflict);
    }
}
