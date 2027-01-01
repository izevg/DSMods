using System;
using System.Reflection;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StockPumpIntegrationTests
{
    [Fact]
    public void PumpDefersThisFramesStartsAndNextFrameStillStartsTheOversizedShelf()
    {
        using var game = new StockBudgetFixture();

        var (spent, overspentStart, quietStart) = game.PlayFrames(12d, 6d);

        Assert.Equal(12d, spent);
        Assert.False(overspentStart);
        Assert.True(quietStart);
    }

    [Fact]
    public void RecordedFinishesCannotReopenAnAlreadySpentFrameForNewBuilds()
    {
        using var game = new StockBudgetFixture();
        game.Configure(false, false, true, priorMs: 3d, pumpMs: 0d);
        RecordOneFinish();

        bool allowed = game.Afford(6d, false);

        Assert.False(allowed);
    }

    [Fact]
    public void SameTickRunningClockFinishCannotReopenOverspentFrameForNewStart()
    {
        using var game = new StockBudgetFixture();
        game.Configure(false, false, true, priorMs: 0d, pumpMs: 1d);
        _ = game.Afford(0.1d, true);
        StockBudgetFixture.SimulateRunningFinish(2.05d);
        int unaffordableBefore = StockBatcher.Unaffordable;

        bool allowed = game.Afford(6d, false);

        Assert.False(allowed);
        Assert.Equal(unaffordableBefore + 1, StockBatcher.Unaffordable);
    }

    [Fact]
    public void QuietFrameAfterSameTickFinishStillAdmitsOversizedShelfUnderBacklog()
    {
        using var game = new StockBudgetFixture();

        (bool blockedOnFinishFrame, bool allowedOnQuietFrame, bool blockedAgainOnOverspentPump) =
            game.PlayBacklogSequence(pumpMs: 1d, finishClockMs: 2.05d, nextPumpMs: 3.0d, estMs: 6d);

        Assert.False(blockedOnFinishFrame);
        Assert.True(allowedOnQuietFrame);
        Assert.False(blockedAgainOnOverspentPump);
    }

    [Fact]
    public void SettlingAnOrdinaryBatchDoesNotReopenTheCurrentFrameBudget()
    {
        using var game = new StockBudgetFixture();
        game.Configure(false, false, true, priorMs: 3d, pumpMs: 7d);
        var batch = new StockBatcher.Batch { built = true };

        StockRebuildPatch.BatchSettled(batch, true);

        Assert.Equal(10d, StockBatcher.budgetUsed);
        Assert.False(game.Afford(6d, false));
        game.Configure(false, false, true, priorMs: 0d, pumpMs: 0d);
        Assert.True(game.Afford(6d, false));
    }

    private static void RecordOneFinish()
    {
        StockBatcher.buildsThisFrame = 1;
        StockBatcher.finishesThisFrame = 1;
        StockBatcher.finishMsThisFrame = 2d;
    }

    [Theory]
    [InlineData(true, false, true, false, 6d)]
    [InlineData(false, true, true, false, 6d)]
    [InlineData(false, false, false, false, 6d)]
    [InlineData(false, false, true, true, 0d)]
    public void AffordPreservesLoadingHoldUnslicedAndFinishAdmission(
        bool loading,
        bool hold,
        bool sliced,
        bool finish,
        double estimate
    )
    {
        using var game = new StockBudgetFixture();
        game.Configure(
            loading,
            hold,
            sliced,
            priorMs: finish ? 2.5d : 0d,
            pumpMs: finish ? 0d : 12d
        );

        bool allowed = game.Afford(estimate, finish);

        Assert.True(allowed);
    }

    private sealed class StockBudgetFixture : IDisposable
    {
        private readonly Harmony _harmony = new("test.proton-perf.stock-behavior");
        private readonly Func<double, bool, bool> _afford;
        private readonly Action _chargePump = AccessTools
            .DeclaredMethod(typeof(StockRebuildPatch), "ChargePump")
            .CreateDelegate<Action>();

        internal StockBudgetFixture()
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(StockBatcher), "Afford");
            MethodInfo wrapper = _harmony.Patch(
                target,
                prefix: new HarmonyMethod(
                    typeof(StockRebuildPatch),
                    nameof(StockRebuildPatch.Afford)
                )
            );
            _afford = wrapper.CreateDelegate<Func<double, bool, bool>>();
        }

        internal bool Afford(double estimate, bool finish) => _afford(estimate, finish);

        internal (double Spent, bool OverspentStart, bool QuietStart) PlayFrames(
            double pumpMs,
            double estimate
        )
        {
            Configure(false, false, true, 0d, pumpMs);
            double spent = StockBatcher.budgetUsed;
            bool overspent = Afford(estimate, false);
            Configure(false, false, true, 0d, 0d);
            return (spent, overspent, Afford(estimate, false));
        }

        internal static void SimulateRunningFinish(double minElapsedMs)
        {
            StockBatcher.clock.Restart();
            while (StockBatcher.clock.Elapsed.TotalMilliseconds < minElapsedMs)
            {
                System.Threading.Thread.SpinWait(50);
            }

            RecordOneFinish();
        }

        internal (bool OnFinishFrame, bool OnQuietFrame, bool OnOverspentPump) PlayBacklogSequence(
            double pumpMs,
            double finishClockMs,
            double nextPumpMs,
            double estMs
        )
        {
            Configure(false, false, true, priorMs: 0d, pumpMs: pumpMs);
            SimulateRunningFinish(finishClockMs);
            bool onFinish = Afford(estMs, false);

            Configure(false, false, true, priorMs: 0d, pumpMs: 0d);
            bool onQuiet = Afford(estMs, false);

            Configure(false, false, true, priorMs: 0d, pumpMs: nextPumpMs);
            bool onOverspent = Afford(estMs, false);
            return (onFinish, onQuiet, onOverspent);
        }

        internal void Configure(bool loading, bool hold, bool sliced, double priorMs, double pumpMs)
        {
            StockBatcher.clock.Reset();
            StockBatcher.buildsThisFrame = 0;
            StockBatcher.finishesThisFrame = 0;
            StockBatcher.finishMsThisFrame = 0d;
            StockBatcher.Loading = loading;
            StockBatcher.hold = hold;
            StockBatcher.SwSlice.On = sliced;
            StockBatcher.budgetUsed = priorMs;
            StockBatcher.phasePump = pumpMs;
            _chargePump();
        }

        public void Dispose()
        {
            Configure(false, false, true, 0d, 0d);
            StockBatcher.Unaffordable = 0;
            ((IDisposable)_harmony).Dispose();
        }
    }
}
