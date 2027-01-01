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
        LevelCache cache,
        DepthGame depth,
        string level,
        int frame,
        bool forceRebuild
    )
    {
        cache.LastCheckedFrame = frame;
        cache.OverlayRevision = RobotFloorOverlay.Refresh(
            cache.Grid,
            depth,
            level,
            forceRebuild ? null : cache.OverlayRevision
        );
    }

    private static void PublishIncrementalBuild(
        LevelCache cache,
        RobotFloorStaticBuilder.PendingStaticBuild completed,
        ShopGame shop,
        DepthGame depth,
        int stage,
        int frame
    )
    {
        cache.Grid = completed.StagingGrid;
        cache.HasPublishedGrid = true;
        cache.ShopRef = new WeakReference<ShopGame>(shop);
        cache.DepthRef = new WeakReference<DepthGame>(depth);
        cache.Stage = stage;
        cache.OverlayRevision = completed.FinalOverlayRevision;
        cache.LastCheckedFrame = frame;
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
        cache.OverlayRevision = null;
        cache.LastCheckedFrame = -1;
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
