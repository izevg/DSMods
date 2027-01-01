using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class StockPumpBudgetTests
{
    [Fact]
    public void OverspentPumpConsumesTheFrameBudgetForNewBuilds()
    {
        const double budgetMs = 2.5;

        double charged = StockPumpBudget.ChargePumpMs(0d, 12d, sliceActive: true);
        bool blocked = StockPumpBudget.BlocksStart(
            charged,
            budgetMs,
            sliceActive: true,
            finish: false
        );

        Assert.Equal(12d, charged);
        Assert.True(blocked);
    }

    [Fact]
    public void RunningClockOverrunCombinesWithPumpToBlockNewStart()
    {
        const double budgetMs = 2.5;
        double charged = StockPumpBudget.ChargePumpMs(0d, 1.0d, sliceActive: true);

        double liveSpent = StockPumpBudget.ComputeLiveSpentMs(charged, clockElapsedMs: 2.02d);
        bool blocked = StockPumpBudget.BlocksStart(
            liveSpent,
            budgetMs,
            sliceActive: true,
            finish: false
        );

        Assert.Equal(3.02d, liveSpent, precision: 6);
        Assert.True(blocked);
    }

    [Fact]
    public void QuietNextFrameLeavesAnOversizedFirstBuildToVanillaAdmission()
    {
        const double budgetMs = 2.5;

        double charged = StockPumpBudget.ChargePumpMs(0d, 0d, sliceActive: true);
        double liveSpent = StockPumpBudget.ComputeLiveSpentMs(charged, clockElapsedMs: 0.2d);
        bool blocked = StockPumpBudget.BlocksStart(
            liveSpent,
            budgetMs,
            sliceActive: true,
            finish: false
        );

        Assert.Equal(0.2d, liveSpent, precision: 6);
        Assert.False(blocked);
    }

    [Theory]
    [InlineData(false, false, 0d)]
    [InlineData(true, true, 12d)]
    public void FinishOrUnslicedWorkBypassesTheNewStartGuard(
        bool sliceActive,
        bool finish,
        double expected
    )
    {
        double charged = StockPumpBudget.ChargePumpMs(0d, 12d, sliceActive);
        double liveSpent = StockPumpBudget.ComputeLiveSpentMs(charged, clockElapsedMs: 3.0d);
        bool blocked = StockPumpBudget.BlocksStart(liveSpent, 2.5d, sliceActive, finish);

        Assert.Equal(expected, charged);
        Assert.False(blocked);
    }
}
