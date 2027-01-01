using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static partial class RobotFloorMap
{
    private static bool AdvanceIncrementalBuild(
        OwnerCache owner,
        LevelCache cache,
        ShopGame shop,
        DepthGame depth,
        string level,
        int stage,
        DirtGrid dirtGrid,
        int frame
    )
    {
        bool hasMatchingPending =
            cache.PendingBuild != null && cache.PendingBuild.Matches(shop, depth, stage, dirtGrid);
        if (hasMatchingPending && cache.LastBuildStepFrame == frame)
        {
            return false;
        }

        double minRequiredMs =
            hasMatchingPending
            && cache.PendingBuild!.Phase == RobotFloorStaticBuilder.BuildPhase.DynamicOverlay
                ? RobotFloorStaticBuilder.DynamicOverlayReserveMs
                : RobotFloorStaticBuilder.MinSliceBudgetMs;
        if (!owner.Budget.TryAcquire(frame, level, minRequiredMs, out double budgetMs))
        {
            cache.WaitingForBuildBudget = true;
            return false;
        }

        cache.WaitingForBuildBudget = false;
        long sliceStartTicks = RobotWorld.Current.GetTimestamp();
        bool didSetupWork = false;
        if (!hasMatchingPending)
        {
            cache.PendingBuild = RobotFloorStaticBuilder.BeginIncremental(
                shop,
                depth,
                level,
                stage,
                dirtGrid
            );
            didSetupWork = true;
        }

        cache.LastBuildStepFrame = frame;
        bool completed = RobotFloorStaticBuilder.StepSlice(
            cache.PendingBuild!,
            sliceStartTicks,
            budgetMs,
            didSetupWork,
            frame
        );
        double elapsedMs =
            (RobotWorld.Current.GetTimestamp() - sliceStartTicks) * 1000.0 / Stopwatch.Frequency;
        owner.Budget.RecordElapsed(elapsedMs);
        if (!completed)
        {
            return false;
        }

        RobotFloorStaticBuilder.PendingStaticBuild completedBuild = cache.PendingBuild!;
        cache.PendingBuild = null;
        owner.Budget.ClearLevel(level);
        PublishIncrementalBuild(cache, completedBuild, shop, depth, stage, frame);
        return true;
    }

    internal sealed class FrameBuildBudget(
        double frameBudgetMs = RobotFloorStaticBuilder.DefaultFrameBudgetMs
    )
    {
        private readonly List<string> _deferredLevels = new(4);
        private int _frame = -1;
        private double _remainingMs;
        private string? _preferredLevel;
        private bool _preferredServedThisFrame;

        internal bool TryAcquire(
            int frame,
            string level,
            double minRequiredMs,
            out double grantedBudgetMs
        )
        {
            BeginFrameIfNeeded(frame);
            if (ShouldYieldToPreferred(level) || _remainingMs < minRequiredMs)
            {
                EnqueueDeferred(level);
                grantedBudgetMs = 0.0;
                return false;
            }

            if (string.Equals(_preferredLevel, level, StringComparison.Ordinal))
            {
                _preferredServedThisFrame = true;
            }

            grantedBudgetMs = _remainingMs;
            return true;
        }

        internal void RecordElapsed(double elapsedMs)
        {
            if (elapsedMs <= 0.0)
            {
                return;
            }

            _remainingMs = Math.Max(0.0, _remainingMs - elapsedMs);
        }

        internal void ClearLevel(string level)
        {
            if (string.Equals(_preferredLevel, level, StringComparison.Ordinal))
            {
                _preferredLevel = null;
                _preferredServedThisFrame = false;
            }

            for (int i = _deferredLevels.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_deferredLevels[i], level, StringComparison.Ordinal))
                {
                    _deferredLevels.RemoveAt(i);
                }
            }
        }

        private void BeginFrameIfNeeded(int frame)
        {
            if (_frame == frame)
            {
                return;
            }

            _frame = frame;
            _remainingMs = frameBudgetMs;
            _preferredServedThisFrame = false;
            if (_deferredLevels.Count > 0)
            {
                _preferredLevel = _deferredLevels[0];
                _deferredLevels.RemoveAt(0);
            }
            else
            {
                _preferredLevel = null;
            }
        }

        private bool ShouldYieldToPreferred(string level) =>
            _preferredLevel != null
            && !_preferredServedThisFrame
            && !string.Equals(_preferredLevel, level, StringComparison.Ordinal);

        private void EnqueueDeferred(string level)
        {
            for (int i = 0; i < _deferredLevels.Count; i++)
            {
                if (string.Equals(_deferredLevels[i], level, StringComparison.Ordinal))
                {
                    return;
                }
            }

            _deferredLevels.Add(level);
        }
    }
}
