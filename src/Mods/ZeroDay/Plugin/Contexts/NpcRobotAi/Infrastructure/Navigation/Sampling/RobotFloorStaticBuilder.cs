using System;
using System.Diagnostics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static partial class RobotFloorStaticBuilder
{
    internal const double DefaultFrameBudgetMs = 1.35;

    internal const double DynamicOverlayReserveMs = 0.50;

    internal const double MinSliceBudgetMs = 0.15;

    private const int ErosionCellsPerCheck = 64;

    private static Action<SliceObservation>? s_sliceObserver;

    internal static double LastSliceMs { get; private set; }

    internal static int SliceCounter { get; private set; }

    internal static IDisposable ObserveSlices(Action<SliceObservation> observer)
    {
        Action<SliceObservation>? previous = s_sliceObserver;
        s_sliceObserver = observer;
        return new SliceObserverScope(previous);
    }

    internal static void RebuildSync(
        RobotFloorGrid grid,
        ShopGame shop,
        DepthGame depth,
        string level,
        int stage
    )
    {
        grid.BeginStaticBuild();
        if (depth.plan == null)
        {
            grid.FinalizeStaticErosion();
            return;
        }

        FloorPlanView view = depth.plan.View(stage, level);
        float floorY = PlanSpace.FloorY(level);
        for (int cy = 0; cy < grid.Height; cy++)
        {
            BuildFloorSupportRow(grid, shop, view, floorY, cy, 0, grid.Width);
        }

        int blocksH = (grid.Height + 3) / 4;
        int blocksW = (grid.Width + 3) / 4;
        for (int by = 0; by < blocksH; by++)
        {
            for (int bx = 0; bx < blocksW; bx++)
            {
                _ = MarkStaticWallBlock(grid, floorY, bx, by);
            }
        }

        grid.FinalizeStaticErosion();
    }

    internal static PendingStaticBuild BeginIncremental(
        ShopGame shop,
        DepthGame depth,
        string level,
        int stage,
        DirtGrid dirtGrid
    )
    {
        var staging = new RobotFloorGrid(dirtGrid.x0, dirtGrid.y0, dirtGrid.w, dirtGrid.h);
        staging.BeginStaticBuild();
        FloorPlanView? view = depth.plan != null ? depth.plan.View(stage, level) : null;
        return new PendingStaticBuild(shop, depth, view, level, stage, staging);
    }

    internal static bool StepSlice(
        PendingStaticBuild build,
        long sliceStartTicks,
        double budgetMs,
        bool didSetupWork,
        int frame,
        RobotObstacleIndex? obstacles
    )
    {
        if (build.Phase == BuildPhase.Complete)
        {
            return true;
        }

        long budgetTicks = Math.Max(1L, (long)(budgetMs * Stopwatch.Frequency / 1000.0));
        bool didWork = didSetupWork;

        if (build.View == null && build.Phase < BuildPhase.DynamicOverlay)
        {
            build.StagingGrid.FinalizeStaticErosion();
            build.Phase = BuildPhase.DynamicOverlay;
            didWork = true;
        }

        if (
            build.Phase == BuildPhase.FloorSupport
            && (!didWork || RobotWorld.Current.GetTimestamp() - sliceStartTicks < budgetTicks)
        )
        {
            didWork |= StepSupportPhase(build, sliceStartTicks, budgetTicks);
        }

        if (
            build.Phase == BuildPhase.StaticWalls
            && (!didWork || RobotWorld.Current.GetTimestamp() - sliceStartTicks < budgetTicks)
        )
        {
            didWork |= StepWallsPhase(build, sliceStartTicks, budgetTicks);
        }

        if (
            build.Phase == BuildPhase.StaticErosion
            && (!didWork || RobotWorld.Current.GetTimestamp() - sliceStartTicks < budgetTicks)
        )
        {
            didWork |= StepErosionPhase(build, sliceStartTicks, budgetTicks);
        }

        if (build.Phase == BuildPhase.DynamicOverlay)
        {
            StepDynamicOverlayPhase(build, sliceStartTicks, budgetTicks, didWork, frame, obstacles);
        }

        double elapsedMs =
            (RobotWorld.Current.GetTimestamp() - sliceStartTicks) * 1000.0 / Stopwatch.Frequency;
        LastSliceMs = elapsedMs;
        SliceCounter++;
        bool completed = build.Phase == BuildPhase.Complete;
        s_sliceObserver?.Invoke(new SliceObservation(frame, build.Level, elapsedMs, completed));
        return completed;
    }

    private static bool StepErosionPhase(
        PendingStaticBuild build,
        long startTicks,
        long budgetTicks
    )
    {
        RobotFloorGrid grid = build.StagingGrid;
        int totalCells = grid.CellCount;
        bool didWork = false;
        while (build.NextErosionCell < totalCells)
        {
            build.NextErosionCell = grid.ProcessStaticErosionCells(
                build.NextErosionCell,
                ErosionCellsPerCheck
            );
            didWork = true;
            if (RobotWorld.Current.GetTimestamp() - startTicks >= budgetTicks)
            {
                break;
            }
        }

        if (build.NextErosionCell >= totalCells)
        {
            grid.CompleteStaticErosion();
            build.Phase = BuildPhase.DynamicOverlay;
        }

        return didWork;
    }

    private static void StepDynamicOverlayPhase(
        PendingStaticBuild build,
        long startTicks,
        long budgetTicks,
        bool didWork,
        int frame,
        RobotObstacleIndex? obstacles
    )
    {
        long reserveTicks = Math.Max(
            1L,
            (long)(DynamicOverlayReserveMs * Stopwatch.Frequency / 1000.0)
        );
        long remainingTicks = budgetTicks - (RobotWorld.Current.GetTimestamp() - startTicks);
        if (didWork && remainingTicks < reserveTicks)
        {
            return;
        }

        if (obstacles is null)
        {
            build.Overlay.RefreshReference(
                build.StagingGrid,
                build.Depth,
                build.Level,
                frame,
                force: true
            );
        }
        else
        {
            obstacles.Verify(build.Depth, frame, force: true);
            build.Overlay.Refresh(obstacles, build.StagingGrid, build.Level, force: true);
        }
        build.Phase = BuildPhase.Complete;
    }

    internal enum BuildPhase
    {
        FloorSupport,
        StaticWalls,
        StaticErosion,
        DynamicOverlay,
        Complete,
    }

    internal sealed class PendingStaticBuild(
        ShopGame shop,
        DepthGame depth,
        FloorPlanView? view,
        string level,
        int stage,
        RobotFloorGrid stagingGrid
    )
    {
        internal ShopGame Shop { get; } = shop;

        internal DepthGame Depth { get; } = depth;

        internal FloorPlanView? View { get; } = view;

        internal string Level { get; } = level;

        internal float FloorY { get; } = PlanSpace.FloorY(level);

        internal int Stage { get; } = stage;

        private int NavVersion { get; } = ShopNavMesh.Version;

        internal RobotFloorGrid StagingGrid { get; } = stagingGrid;

        internal BuildPhase Phase { get; set; } = BuildPhase.FloorSupport;

        internal int NextSupportRow { get; set; }

        internal int NextSupportCol { get; set; }

        internal int NextWallBlockRow { get; set; }

        internal int NextWallBlockCol { get; set; }

        internal int NextErosionCell { get; set; }

        internal RobotObstacleIndex.Publication Overlay { get; } = new();

        internal bool Matches(ShopGame shop, DepthGame depth, int stage, DirtGrid dirtGrid) =>
            ReferenceEquals(Shop, shop)
            && ReferenceEquals(Depth, depth)
            && Stage == stage
            && NavVersion == ShopNavMesh.Version
            && StagingGrid.Width == dirtGrid.w
            && StagingGrid.Height == dirtGrid.h
            && MathF.Abs(StagingGrid.OriginX - dirtGrid.x0) <= 1e-4f
            && MathF.Abs(StagingGrid.OriginY - dirtGrid.y0) <= 1e-4f;
    }

    internal readonly struct SliceObservation(
        int frame,
        string level,
        double elapsedMs,
        bool completed
    )
    {
        internal int Frame { get; } = frame;

        internal string Level { get; } = level;

        internal double ElapsedMs { get; } = elapsedMs;

        internal bool Completed { get; } = completed;
    }

    private sealed class SliceObserverScope(Action<SliceObservation>? previous) : IDisposable
    {
        public void Dispose() => s_sliceObserver = previous;
    }
}
