using DojinshiShop.ModsBase.Domain.Scheduling;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Scheduling;

public sealed class CooperativeFrameBudgetTests
{
    [Fact]
    public void DeferredLevelGetsPriorityOnTheNextFrameAndClearsCleanly()
    {
        var budget = new CooperativeFrameBudget(frameBudgetMs: 2.0);

        bool firstOk = budget.TryAcquire(frame: 1, "1F", minRequiredMs: 0.5, out double firstGrant);
        budget.RecordElapsed(1.8);
        bool secondOk = budget.TryAcquire(
            frame: 1,
            "2F",
            minRequiredMs: 0.5,
            out double secondGrant
        );

        bool yieldToPreferred = budget.TryAcquire(
            frame: 2,
            "1F",
            minRequiredMs: 0.5,
            out double yieldGrant
        );
        bool preferredOk = budget.TryAcquire(
            frame: 2,
            "2F",
            minRequiredMs: 0.5,
            out double preferredGrant
        );
        bool followUpOk = budget.TryAcquire(
            frame: 2,
            "1F",
            minRequiredMs: 0.5,
            out double followUpGrant
        );

        Assert.True(firstOk);
        Assert.Equal(2.0, firstGrant, precision: 6);
        Assert.False(secondOk);
        Assert.Equal(0.0, secondGrant, precision: 6);
        Assert.False(yieldToPreferred);
        Assert.Equal(0.0, yieldGrant, precision: 6);
        Assert.True(preferredOk);
        Assert.Equal(2.0, preferredGrant, precision: 6);
        Assert.True(followUpOk);
        Assert.Equal(2.0, followUpGrant, precision: 6);
    }

    [Fact]
    public void WorkParticipantsShareFrameBudgetAndPreventDuplicateSameFrameSlices()
    {
        var budget = new CooperativeFrameBudget(frameBudgetMs: 3.0);
        var workerA = new CooperativeFrameBudget.Participant();
        var workerB = new CooperativeFrameBudget.Participant();
        var requestA = new object();
        var requestB = new object();
        budget.TrackWork(workerA, pending: true);
        budget.TrackWork(workerB, pending: true);

        double sliceA = budget.AcquireWork(frame: 1, workerA, requestA, priority: false);
        double duplicateA = budget.AcquireWork(frame: 1, workerA, requestA, priority: false);
        bool canRetrySame = budget.CanAcquireWork(frame: 1, workerA, requestA);
        budget.RecordElapsed(sliceA);
        double sliceB = budget.AcquireWork(frame: 1, workerB, requestB, priority: true);

        Assert.Equal(1.5, sliceA, precision: 6);
        Assert.Equal(0.0, duplicateA, precision: 6);
        Assert.False(canRetrySame);
        Assert.Equal(1.5, sliceB, precision: 6);
    }

    [Fact]
    public void StarvedParticipantBecomesPreferredNextFrameAndCancelReleasesPendingState()
    {
        var budget = new CooperativeFrameBudget(frameBudgetMs: 1.0);
        var active = new CooperativeFrameBudget.Participant();
        var starved = new CooperativeFrameBudget.Participant();
        var reqActive = new object();
        var reqStarved = new object();

        double grantActive = budget.AcquireWork(frame: 1, active, reqActive, priority: false);
        budget.RecordElapsed(grantActive);
        budget.DeferWork(frame: 1, starved);

        bool blocked = budget.CanAcquireWork(frame: 2, active, new object());
        bool allowedStarved = budget.CanAcquireWork(frame: 2, starved, reqStarved);
        starved.Cancel();
        bool unblockedAfterCancel = budget.CanAcquireWork(frame: 2, active, new object());

        Assert.Equal(1.0, grantActive, precision: 6);
        Assert.False(blocked);
        Assert.True(allowedStarved);
        Assert.True(unblockedAfterCancel);
    }

    [Fact]
    public void ClearLevelDropsDeferredAndPreferredSchedulingForThatLevel()
    {
        var budget = new CooperativeFrameBudget(frameBudgetMs: 1.0);
        budget.TryAcquire(frame: 1, "1F", minRequiredMs: 0.5, out _);
        budget.RecordElapsed(1.0);
        budget.TryAcquire(frame: 1, "2F", minRequiredMs: 0.5, out _);

        budget.ClearLevel("2F");
        bool immediate = budget.TryAcquire(frame: 2, "1F", minRequiredMs: 0.5, out double granted);

        Assert.True(immediate);
        Assert.Equal(1.0, granted, precision: 6);
    }
}
