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
            frame,
            NpcRobotAiModule.IndexedObstacleOverlay ? owner.Obstacles : null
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
        PublishIncrementalBuild(cache, completedBuild, shop, depth, stage);
        return true;
    }
}
