using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game.Cleaning;
using UnityEngine;
using UnityEngine.AI;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotVacState
{
    private static ConditionalWeakTable<RobotVac, RobotRuntime> s_states = new();

    internal static void ResetAll() =>
        s_states = new ConditionalWeakTable<RobotVac, RobotRuntime>();

    internal static bool TryGetState(RobotVac robot, out RobotRuntime state) =>
        s_states.TryGetValue(robot, out state);

    internal static RobotRuntime GetOrCreateState(RobotVac robot) =>
        s_states.GetValue(robot, static r => new RobotRuntime(RobotWorld.Current.GetCollider(r)));

    internal static void RegisterBuilt(RobotVac robot, RobotRuntime state)
    {
        s_states.Remove(robot);
        s_states.Add(robot, state);
    }
}

internal sealed class RobotRuntime
{
    private const float SafeAnchorSpacingSquared = 0.08f * 0.08f;
    private const float MinRetreatDistanceSquared = 0.05f * 0.05f;

    private readonly HashSet<int> _failedBlocks = new();
    private int _failedBlocksRevision = -1;
    private WeakReference<RobotFloorGrid>? _failedBlocksGrid;
    private int _skipTopologyRevision = -1;
    private WeakReference<RobotFloorGrid>? _skipTopologyGrid;

    private System.Numerics.Vector3 _lastSafePosition;
    private System.Numerics.Vector3 _previousSafePosition;
    private bool _hasPreviousSafePosition;

    internal RobotRuntime(BoxCollider? collider) => Collider = collider;

    internal BoxCollider? Collider { get; }

    internal PathRetry ReturnPath { get; } = new();

    internal RobotProgressTracker Progress { get; } = new();

    internal RobotRouteSearchBuffer RouteBuffer { get; } = new();

    internal List<Planar> ReferenceWaypoints { get; } = new(16);

    internal RobotRoutePlanner.RouteJob? Route { get; set; }

    internal bool HasPendingRoute => Route != null;

    internal RobotRouteKind RouteKind { get; set; }

    internal Planar RouteGoal { get; set; }

    internal float RouteThreshold { get; set; }

    internal RobotDirtIndex.Snapshot? WaitingDirt { get; set; }

    internal float RouteRecheckAfter { get; set; }

    internal int RouteBlock { get; set; } = -1;

    internal CooperativeFrameBudget.Participant BudgetParticipant { get; } = new();

    internal bool DeferringForDirtRoute { get; set; }

    internal bool DeferringForDetour { get; set; }

    internal bool ReturnUsingAlternate { get; set; }

    internal bool DetourPending =>
        DeferringForDetour || (RouteKind == RobotRouteKind.Detour && HasPendingRoute);

    internal RobotBrushApproach BrushApproach { get; } = new();

    internal void CancelRoute()
    {
        Route = null;
        WaitingDirt = null;
        BudgetParticipant.Cancel();
        DeferringForFloorBuild = false;
        DeferringForDirtRoute = false;
        DeferringForDetour = false;
    }

    internal bool JoiningFloorGrid { get; set; }

    internal bool RetreatingToSafePose { get; set; }

    internal bool DeferringForFloorBuild { get; set; }

    internal bool DeferredPickJustOccurred { get; set; }

    internal bool ManualStartPending { get; set; }

    internal bool ManualStartQueuedThisToggle { get; set; }

    internal float DeferredPickMinDirt { get; set; } = 0.08f;

    internal bool MidRouteDetourAttempted { get; set; }

    internal bool HasLastSafePosition { get; private set; }

    internal Vector3 LastSafePosition =>
        new(_lastSafePosition.X, _lastSafePosition.Y, _lastSafePosition.Z);

    internal float WipeDwellSeconds { get; set; }

    internal float CurrentMinDirt { get; set; } = 0.08f;

    internal int TargetBlockId { get; set; } = -1;

    internal int LastRetryTopologyRevision { get; set; }

    internal void RecordSafePosition(Vector3 position)
    {
        var candidate = new System.Numerics.Vector3(position.x, position.y, position.z);
        if (!HasLastSafePosition)
        {
            _lastSafePosition = candidate;
            HasLastSafePosition = true;
            return;
        }

        if (
            System.Numerics.Vector3.DistanceSquared(candidate, _lastSafePosition)
            >= SafeAnchorSpacingSquared
        )
        {
            _previousSafePosition = _lastSafePosition;
            _hasPreviousSafePosition = true;
            _lastSafePosition = candidate;
        }
    }

    internal bool TryGetRetreatPosition(
        RobotVac robot,
        Vector3 currentPosition,
        out Vector3 retreatPosition
    )
    {
        if (HasLastSafePosition)
        {
            Vector3 latest = LastSafePosition;
            if (
                (latest - currentPosition).sqrMagnitude > MinRetreatDistanceSquared
                && RobotWorld.Current.IsWalkablePosition(robot, latest)
            )
            {
                retreatPosition = latest;
                return true;
            }
        }

        if (_hasPreviousSafePosition)
        {
            Vector3 previous = new(
                _previousSafePosition.X,
                _previousSafePosition.Y,
                _previousSafePosition.Z
            );
            if (
                (previous - currentPosition).sqrMagnitude > MinRetreatDistanceSquared
                && RobotWorld.Current.IsWalkablePosition(robot, previous)
            )
            {
                retreatPosition = previous;
                return true;
            }
        }

        retreatPosition = default;
        return false;
    }

    internal bool HasTopologyRevisionChanged(int revision, RobotFloorGrid? grid = null) =>
        (
            _failedBlocksRevision >= 0
            && (
                _failedBlocksRevision != revision || HasGridInstanceChanged(_failedBlocksGrid, grid)
            )
        )
        || (
            _skipTopologyRevision >= 0
            && (
                _skipTopologyRevision != revision || HasGridInstanceChanged(_skipTopologyGrid, grid)
            )
        );

    internal void SyncTopologyRevision(
        int revision,
        Dictionary<int, float>? robotSkip = null,
        RobotFloorGrid? grid = null
    )
    {
        if (_failedBlocksRevision < 0)
        {
            _failedBlocksRevision = revision;
            UpdateGridRef(ref _failedBlocksGrid, grid);
        }
        else if (
            _failedBlocksRevision != revision
            || HasGridInstanceChanged(_failedBlocksGrid, grid)
        )
        {
            _failedBlocks.Clear();
            MidRouteDetourAttempted = false;
            _failedBlocksRevision = revision;
            UpdateGridRef(ref _failedBlocksGrid, grid);
        }

        if (robotSkip is null)
        {
            return;
        }

        if (robotSkip.Count == 0 || _skipTopologyRevision < 0)
        {
            _skipTopologyRevision = revision;
            UpdateGridRef(ref _skipTopologyGrid, grid);
            return;
        }

        if (_skipTopologyRevision != revision || HasGridInstanceChanged(_skipTopologyGrid, grid))
        {
            robotSkip.Clear();
            _skipTopologyRevision = revision;
            UpdateGridRef(ref _skipTopologyGrid, grid);
        }
    }

    internal void RecordSkipRevision(int revision, RobotFloorGrid? grid = null)
    {
        _skipTopologyRevision = revision;
        UpdateGridRef(ref _skipTopologyGrid, grid);
    }

    internal bool HasFailedBlocks => _failedBlocks.Count > 0;

    internal bool IsBlockFailed(int blockId) => _failedBlocks.Contains(blockId);

    internal void MarkTargetBlockFailed(int revision, RobotFloorGrid? grid = null)
    {
        SyncTopologyRevision(revision, robotSkip: null, grid);
        RecordSkipRevision(revision, grid);
        if (TargetBlockId >= 0)
        {
            _failedBlocks.Add(TargetBlockId);
        }
    }

    internal void ResetOnPark(Dictionary<int, float>? robotSkip = null)
    {
        ReturnPath.Clear();
        CancelRoute();
        ReturnUsingAlternate = false;
        BrushApproach.Clear();
        JoiningFloorGrid = false;
        RetreatingToSafePose = false;
        DeferredPickJustOccurred = false;
        ManualStartPending = false;
        ManualStartQueuedThisToggle = false;
        MidRouteDetourAttempted = false;
        HasLastSafePosition = false;
        _hasPreviousSafePosition = false;
        WipeDwellSeconds = 0f;
        TargetBlockId = -1;
        Progress.Reset();
        Progress.ResetReturnEpisode();
        _failedBlocks.Clear();
        _failedBlocksRevision = -1;
        _failedBlocksGrid = null;
        if (robotSkip is null || robotSkip.Count == 0)
        {
            _skipTopologyRevision = -1;
            _skipTopologyGrid = null;
        }
    }

    private static bool HasGridInstanceChanged(
        WeakReference<RobotFloorGrid>? trackedRef,
        RobotFloorGrid? current
    ) =>
        current is not null
        && trackedRef is not null
        && (
            !trackedRef.TryGetTarget(out RobotFloorGrid? tracked)
            || !ReferenceEquals(tracked, current)
        );

    private static void UpdateGridRef(ref WeakReference<RobotFloorGrid>? slot, RobotFloorGrid? grid)
    {
        if (grid is null)
        {
            return;
        }

        if (
            slot is null
            || !slot.TryGetTarget(out RobotFloorGrid? existing)
            || !ReferenceEquals(existing, grid)
        )
        {
            slot = new WeakReference<RobotFloorGrid>(grid);
        }
    }
}

internal enum RobotRouteKind
{
    Cleaning,
    Detour,
    Returning,
}
