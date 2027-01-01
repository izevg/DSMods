using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class PathRetryTests
{
    [Theory]
    [InlineData(10f, false)]
    [InlineData(11.49f, false)]
    [InlineData(11.5f, true)]
    [InlineData(20f, true)]
    public void FailedReturnPathWaitsForRetryDeadline(float now, bool expected)
    {
        var retry = new PathRetry();
        retry.Delay(10f);

        bool due = retry.IsDue(now);

        Assert.True(retry.Pending);
        Assert.Equal(expected, due);
    }

    [Fact]
    public void AFailedRetryStartsAFreshCooldown()
    {
        var retry = new PathRetry();
        retry.Delay(10f);
        retry.Delay(11.5f);

        bool due = retry.IsDue(12.99f);

        Assert.False(due);
    }

    [Fact]
    public void SuccessfulPathOrParkingClearsPendingRetry()
    {
        var retry = new PathRetry();
        retry.Delay(10f);

        retry.Clear();

        Assert.False(retry.Pending);
        Assert.False(retry.IsDue(20f));
    }

    [Fact]
    public void ANewRobotHasNoPendingRetry()
    {
        var retry = new PathRetry();

        bool due = retry.IsDue(20f);

        Assert.False(due);
    }
}
