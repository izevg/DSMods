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
    private static void RefreshDynamicOverlayIfNeeded(
        OwnerCache owner,
        LevelCache cache,
        DepthGame depth,
        string level,
        int frame,
        bool forceRebuild,
        bool refreshDynamic
    )
    {
        if (!NpcRobotAiModule.IndexedObstacleOverlay)
        {
            cache.Overlay.RefreshReference(
                cache.Grid,
                depth,
                level,
                frame,
                forceRebuild || refreshDynamic
            );
            return;
        }

        owner.Obstacles.Verify(depth, frame, force: forceRebuild, refreshDynamic: refreshDynamic);
        cache.Overlay.Refresh(owner.Obstacles, cache.Grid, level, forceRebuild);
    }

    private static void PublishIncrementalBuild(
        LevelCache cache,
        RobotFloorStaticBuilder.PendingStaticBuild completed,
        ShopGame shop,
        DepthGame depth,
        int stage
    )
    {
        cache.Grid = completed.StagingGrid;
        cache.HasPublishedGrid = true;
        cache.ShopRef = new WeakReference<ShopGame>(shop);
        cache.DepthRef = new WeakReference<DepthGame>(depth);
        cache.Stage = stage;
        cache.Overlay = completed.Overlay;
    }

    private static void PublishStaticBuild(
        LevelCache cache,
        RobotFloorGrid completedGrid,
        ShopGame shop,
        DepthGame depth,
        int stage
    )
    {
        cache.Grid = completedGrid;
        cache.HasPublishedGrid = true;
        cache.ShopRef = new WeakReference<ShopGame>(shop);
        cache.DepthRef = new WeakReference<DepthGame>(depth);
        cache.Stage = stage;
        cache.Overlay = new RobotObstacleIndex.Publication();
    }

    private static bool HasStaticCacheChanged(
        LevelCache cache,
        ShopGame shop,
        DepthGame depth,
        int stage,
        DirtGrid dirtGrid
    )
    {
        if (
            cache.ShopRef == null
            || !cache.ShopRef.TryGetTarget(out ShopGame? cachedShop)
            || !ReferenceEquals(cachedShop, shop)
        )
        {
            return true;
        }

        if (
            cache.DepthRef == null
            || !cache.DepthRef.TryGetTarget(out DepthGame? cachedDepth)
            || !ReferenceEquals(cachedDepth, depth)
        )
        {
            return true;
        }

        return cache.Stage != stage || GridDimensionsDiffer(cache.Grid, dirtGrid);
    }

    private static bool GridDimensionsDiffer(RobotFloorGrid grid, DirtGrid dirtGrid) =>
        grid.Width != dirtGrid.w
        || grid.Height != dirtGrid.h
        || MathF.Abs(grid.OriginX - dirtGrid.x0) > 1e-4f
        || MathF.Abs(grid.OriginY - dirtGrid.y0) > 1e-4f;

    private static void EnsureGridDimensions(LevelCache cache, DirtGrid dirtGrid)
    {
        if (GridDimensionsDiffer(cache.Grid, dirtGrid))
        {
            cache.Grid = new RobotFloorGrid(dirtGrid.x0, dirtGrid.y0, dirtGrid.w, dirtGrid.h);
        }
    }
}
