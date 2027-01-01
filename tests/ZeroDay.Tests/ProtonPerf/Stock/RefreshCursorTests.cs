using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class RefreshCursorTests
{
    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(2, 4, 2)]
    [InlineData(4, 4, 0)]
    public void NextRefreshUsesTheShiftedSlotOrWraps(
        int removedIndex,
        int remainingCount,
        int expectedNext
    )
    {
        int previousPosition = removedIndex;

        int cursor = RefreshCursor.AfterRemoval(previousPosition);
        int next = (cursor + 1) % remainingCount;

        Assert.Equal(expectedNext, next);
    }

    [Fact]
    public void RemovingOnlySlotReturnsThePositionBeforeFirst()
    {
        const int onlyIndex = 0;

        int cursor = RefreshCursor.AfterRemoval(onlyIndex);

        Assert.Equal(-1, cursor);
    }
}
