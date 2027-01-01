using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class CardArtTrimBudgetTests
{
    [Theory]
    [InlineData(65536, 20f, 20f)]
    [InlineData(31500, 20f, 20f)]
    [InlineData(28672, 30f, 30f)]
    [InlineData(28671, 20f, 5f)]
    [InlineData(24576, 20f, 5f)]
    [InlineData(16384, 20f, 5f)]
    [InlineData(0, 20f, 5f)]
    [InlineData(-1, 20f, 5f)]
    [InlineData(65536, 0f, 5f)]
    [InlineData(65536, 300f, 60f)]
    [InlineData(65536, float.PositiveInfinity, 60f)]
    [InlineData(65536, float.NaN, 5f)]
    public void IdleDelayAccountsForMemoryAndBoundsConfiguration(
        int memoryMiB,
        float configured,
        float expected
    )
    {
        int reportedMemory = memoryMiB;

        float seconds = CardArtTrimBudget.IdleSeconds(reportedMemory, configured);

        Assert.Equal(expected, seconds);
    }
}
