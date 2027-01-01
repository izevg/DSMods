using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotProgressTrackerTests
{
    [Fact]
    public void ProgressDeadlineDoesNotResetWithoutForwardProgress()
    {
        var tracker = new RobotProgressTracker();
        Vector2 goal = new(0f, 3f);
        tracker.Observe(new Vector2(0f, 0f), goal, cornerIndex: 0, dt: 0.5f, blocked: false);

        tracker.Observe(
            new Vector2(0.02f, -0.005f),
            goal,
            cornerIndex: 0,
            dt: 2.0f,
            blocked: false
        );
        tracker.Observe(new Vector2(0.02f, 0f), goal, cornerIndex: 0, dt: 2.0f, blocked: false);

        Assert.True(tracker.IsStalled);
    }

    [Fact]
    public void ProgressDeadlineResetsOnRealForwardAdvanceTowardCorner()
    {
        var tracker = new RobotProgressTracker();
        Vector2 goal = new(0f, 3f);
        tracker.Observe(new Vector2(0f, 0f), goal, cornerIndex: 0, dt: 0.5f, blocked: false);
        tracker.Observe(new Vector2(0f, 0f), goal, cornerIndex: 0, dt: 3.0f, blocked: false);

        tracker.Observe(new Vector2(0f, 0.05f), goal, cornerIndex: 0, dt: 0.1f, blocked: false);

        Assert.False(tracker.IsStalled);
        Assert.Equal(0f, tracker.StalledSeconds);
    }

    [Fact]
    public void ProgressDeadlineResetsWhenTargetCornerChanges()
    {
        var tracker = new RobotProgressTracker();
        tracker.Observe(new Vector2(0f, 0f), new Vector2(0f, 3f), cornerIndex: 0, dt: 0.5f, false);
        tracker.Observe(new Vector2(0f, 0f), new Vector2(0f, 3f), cornerIndex: 0, dt: 4.0f, false);

        tracker.Observe(new Vector2(0f, 0f), new Vector2(2f, 3f), cornerIndex: 1, dt: 0.1f, false);

        Assert.False(tracker.IsStalled);
    }

    [Fact]
    public void ReturnReplanEpisodeCounterSurvivesCornerResetsUntilExplicitReset()
    {
        var tracker = new RobotProgressTracker();
        tracker.RecordFailedReturnReplan();
        tracker.Reset();
        tracker.RecordFailedReturnReplan();
        tracker.Reset();
        Assert.False(tracker.IsReturnRecoveryExhausted);

        tracker.RecordFailedReturnReplan();
        tracker.Reset();

        Assert.True(tracker.IsReturnRecoveryExhausted);

        tracker.ResetReturnEpisode();
        Assert.False(tracker.IsReturnRecoveryExhausted);
    }

    [Fact]
    public void ReturnReplanExhaustionPersistsAcrossJitterAndResetsOnlyOnMeasuredProgress()
    {
        var tracker = new RobotProgressTracker();
        Vector2 stallPos = new(1.0f, 1.0f);

        tracker.RecordFailedReturnReplan(stallPos);
        tracker.ObserveReturnProgress(new Vector2(1.03f, 1.02f));
        tracker.RecordFailedReturnReplan(stallPos);
        tracker.ObserveReturnProgress(new Vector2(1.05f, 1.00f));
        tracker.RecordFailedReturnReplan(stallPos);

        Assert.True(tracker.IsReturnRecoveryExhausted);
        Assert.Equal(3, tracker.FailedReturnReplans);

        tracker.ObserveReturnProgress(new Vector2(1.13f, 1.00f));

        Assert.False(tracker.IsReturnRecoveryExhausted);
        Assert.Equal(0, tracker.FailedReturnReplans);
    }
}
