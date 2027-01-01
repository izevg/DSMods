using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class ShelfRebuildWindowTests
{
    [Fact]
    public void NoChangeDoesNotDelayABuild()
    {
        var window = new ShelfRebuildWindow();

        bool wait = window.ShouldWait(0, 0.30);

        Assert.False(wait);
    }

    [Theory]
    [InlineData(0.0, 0.30, true)]
    [InlineData(0.29, 0.30, true)]
    [InlineData(0.30, 0.30, false)]
    [InlineData(0.31, 0.30, false)]
    [InlineData(0.0, 0.0, false)]
    [InlineData(0.0, -1.0, false)]
    public void FirstChangeWaitsOnlyForConfiguredQuietPeriod(
        double now,
        double quiet,
        bool expected
    )
    {
        var window = new ShelfRebuildWindow();
        window.RecordChange(0);

        bool wait = window.ShouldWait(now, quiet);

        Assert.Equal(expected, wait);
    }

    [Theory]
    [InlineData(0.30, true)]
    [InlineData(0.49, true)]
    [InlineData(0.50, false)]
    public void AnotherChangeExtendsTheQuietPeriod(double now, bool expected)
    {
        var window = new ShelfRebuildWindow();
        window.RecordChange(0);
        window.RecordChange(0.20);

        bool wait = window.ShouldWait(now, 0.30);

        Assert.Equal(expected, wait);
    }

    [Theory]
    [InlineData(1.19, true)]
    [InlineData(1.20, false)]
    [InlineData(1.35, false)]
    public void ContinuousChangesRespectTheHardCeiling(double now, bool expected)
    {
        var window = new ShelfRebuildWindow();
        window.RecordChange(0);
        window.RecordChange(0.25);
        window.RecordChange(0.50);
        window.RecordChange(0.75);
        window.RecordChange(1.00);
        window.RecordChange(1.10);

        bool wait = window.ShouldWait(now, 0.30);

        Assert.Equal(expected, wait);
    }

    [Fact]
    public void ResetAllowsTheNextBurstItsOwnWindow()
    {
        var window = new ShelfRebuildWindow();
        window.RecordChange(0);
        window.Reset();
        window.RecordChange(2);

        bool wait = window.ShouldWait(2.1, 0.30);

        Assert.True(wait);
    }

    [Fact]
    public void ResetRemovesAnyDelayBeforeTheNextChange()
    {
        var window = new ShelfRebuildWindow();
        window.RecordChange(0);
        window.Reset();

        bool wait = window.ShouldWait(0.1, 0.30);

        Assert.False(wait);
    }
}
