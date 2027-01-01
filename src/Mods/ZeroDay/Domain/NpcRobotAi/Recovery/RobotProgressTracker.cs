using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public sealed class RobotProgressTracker
{
    public const float MinProgressMeters = 0.04f;
    public const float ReturnProgressResetMeters = 0.12f;
    public const float CleaningBlockedDeadlineSeconds = 1.5f;
    public const float StallDeadlineSeconds = 4.0f;
    public const int MaxBoundedReturnReplans = 2;

    private const float GoalChangeEpsilonSquared = 0.0004f;
    private const float ReturnProgressResetSquared =
        ReturnProgressResetMeters * ReturnProgressResetMeters;

    private Vector2 _goal;
    private int _cornerIndex;
    private bool _hasGoal;
    private float _bestDistance;
    private Vector2 _returnStallAnchor;
    private bool _hasReturnStallAnchor;

    public float StalledSeconds { get; private set; }

    public float BlockedSeconds { get; private set; }

    public int FailedReturnReplans { get; private set; }

    public bool IsCleaningBlocked => BlockedSeconds >= CleaningBlockedDeadlineSeconds;

    public bool IsStalled => StalledSeconds >= StallDeadlineSeconds;

    public bool IsReturnRecoveryExhausted => FailedReturnReplans > MaxBoundedReturnReplans;

    public void Reset()
    {
        _hasGoal = false;
        _goal = Vector2.Zero;
        _cornerIndex = -1;
        _bestDistance = 0f;
        StalledSeconds = 0f;
        BlockedSeconds = 0f;
    }

    public void RecordFailedReturnReplan() => FailedReturnReplans++;

    public void RecordFailedReturnReplan(Vector2 stallPosition)
    {
        if (!_hasReturnStallAnchor)
        {
            _returnStallAnchor = stallPosition;
            _hasReturnStallAnchor = true;
        }

        FailedReturnReplans++;
    }

    public void ObserveReturnProgress(Vector2 position)
    {
        if (
            FailedReturnReplans > 0
            && _hasReturnStallAnchor
            && Vector2.DistanceSquared(position, _returnStallAnchor) >= ReturnProgressResetSquared
        )
        {
            ResetReturnEpisode();
        }
    }

    public void ResetReturnEpisode()
    {
        FailedReturnReplans = 0;
        _hasReturnStallAnchor = false;
        _returnStallAnchor = Vector2.Zero;
    }

    public void Observe(Vector2 position, Vector2 goal, int cornerIndex, float dt, bool blocked)
    {
        if (dt <= 0f)
        {
            return;
        }

        float distance = Vector2.Distance(position, goal);
        if (
            !_hasGoal
            || cornerIndex != _cornerIndex
            || Vector2.DistanceSquared(goal, _goal) > GoalChangeEpsilonSquared
        )
        {
            _hasGoal = true;
            _goal = goal;
            _cornerIndex = cornerIndex;
            _bestDistance = distance;
            StalledSeconds = 0f;
            BlockedSeconds = 0f;
            return;
        }

        if (distance <= _bestDistance - MinProgressMeters)
        {
            _bestDistance = distance;
            StalledSeconds = 0f;
            BlockedSeconds = 0f;
            return;
        }

        StalledSeconds += dt;
        BlockedSeconds = blocked ? BlockedSeconds + dt : 0f;
    }
}
