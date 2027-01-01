using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class DoorYieldPairTests
{
    [Theory]
    [InlineData(1, 2, true, true)]
    [InlineData(1, 2, false, false)]
    [InlineData(1, 3, true, false)]
    [InlineData(3, 2, true, false)]
    public void TimeoutSuppressesOnlyThatDoorAndStaffWhileInTheZone(
        int door,
        int other,
        bool inDoorZone,
        bool expected
    )
    {
        DoorYieldPair waiting = default(DoorYieldPair).Advance(1, 2, 4f).Advance(1, 2, 4f);

        bool suppressed = waiting.Suppresses(door, other, inDoorZone);

        Assert.Equal(expected, suppressed);
    }

    [Fact]
    public void KeepsYieldingUntilTheEightSecondDeadline()
    {
        DoorYieldPair waiting = default(DoorYieldPair).Advance(1, 2, 7.99f);

        bool suppressed = waiting.Suppresses(1, 2, inDoorZone: true);

        Assert.False(suppressed);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    public void ANewPairGetsItsOwnWait(int door, int other)
    {
        DoorYieldPair waiting = default(DoorYieldPair).Advance(1, 2, 7.99f);

        DoorYieldPair next = waiting.Advance(door, other, 0.02f);

        Assert.False(next.TimedOut);
    }
}
