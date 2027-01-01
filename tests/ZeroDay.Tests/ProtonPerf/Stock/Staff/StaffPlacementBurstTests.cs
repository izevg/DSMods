using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class StaffPlacementBurstTests
{
    [Fact]
    public void GapsBetweenCopiesCoalesceAndAContinuingBurstStillHasAHardDeadline()
    {
        var burst = new StaffPlacementBurst();
        Assert.False(burst.ShouldWait(0d, 0.30d, placingSameSlot: true));

        burst.RecordPlacement(0d);
        Assert.True(burst.ShouldWait(1.19d, 0.30d, placingSameSlot: true));
        burst.RecordPlacement(1.2d);
        burst.RecordPlacement(2.4d);
        burst.RecordPlacement(3.6d);
        burst.RecordPlacement(4.7d);

        Assert.True(burst.ShouldWait(4.79d, 0.30d, placingSameSlot: true));
        Assert.False(burst.ShouldWait(4.8d, 0.30d, placingSameSlot: true));
    }

    [Fact]
    public void SlotSwitchCompletionAndZeroQuietTimeReleaseWaitingImmediately()
    {
        var burst = new StaffPlacementBurst();
        burst.RecordPlacement(1d);

        Assert.True(burst.ShouldWait(1.1d, 0.30d, placingSameSlot: true));
        Assert.False(burst.ShouldWait(1.1d, 0.30d, placingSameSlot: false));
        Assert.False(burst.ShouldWait(1.1d, 0d, placingSameSlot: true));
        Assert.False(burst.ShouldWait(2.5d, 0.30d, placingSameSlot: true));
    }
}
