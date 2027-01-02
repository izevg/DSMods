using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Scheduling;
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
    private static ConditionalWeakTable<CleanSystem, OwnerCache> s_ownerCaches = new();

    private static readonly List<WeakReference<CleanSystem>> TrackedOwners = new(8);

    private static Func<bool> s_isLoadingProvider = static () => StockBatcher.Loading;

    internal static void InvalidateAll()
    {
        s_ownerCaches = new ConditionalWeakTable<CleanSystem, OwnerCache>();
        TrackedOwners.Clear();
        RobotDirtSource.Reset();
        RobotVacState.ResetAll();
        ObstacleEvents.MarkClean();
    }

    internal static void EvictOwner(CleanSystem? clean)
    {
        if (clean is null)
        {
            return;
        }

        s_ownerCaches.Remove(clean);
        for (int i = TrackedOwners.Count - 1; i >= 0; i--)
        {
            if (
                !TrackedOwners[i].TryGetTarget(out CleanSystem? target)
                || ReferenceEquals(target, clean)
            )
            {
                TrackedOwners.RemoveAt(i);
            }
        }
    }

    internal static void MarkObstacleDirty(Component? component = null, bool recollect = false)
    {
        foreach (WeakReference<CleanSystem> reference in TrackedOwners)
        {
            if (
                reference.TryGetTarget(out CleanSystem? clean)
                && clean != null
                && s_ownerCaches.TryGetValue(clean, out OwnerCache? owner)
            )
            {
                owner.Obstacles.MarkDirty(component, recollect);
            }
        }
    }

    internal static bool HasCachedOwner(CleanSystem? clean) =>
        clean is not null && s_ownerCaches.TryGetValue(clean, out _);

    internal static RobotObstacleIndex? GetObstacleIndexForTest(CleanSystem? clean) =>
        clean is not null && s_ownerCaches.TryGetValue(clean, out OwnerCache? owner)
            ? owner.Obstacles
            : null;

    internal static int CountRetainedDestroyedOwners()
    {
        int retainedDestroyed = 0;
        for (int i = TrackedOwners.Count - 1; i >= 0; i--)
        {
            if (!TrackedOwners[i].TryGetTarget(out CleanSystem? target))
            {
                TrackedOwners.RemoveAt(i);
                continue;
            }

            if (!s_ownerCaches.TryGetValue(target, out _))
            {
                TrackedOwners.RemoveAt(i);
                continue;
            }

            if (target == null)
            {
                retainedDestroyed++;
            }
        }

        return retainedDestroyed;
    }

    internal static void RegisterOwnerForTest(CleanSystem clean, string level, RobotFloorGrid grid)
    {
        OwnerCache owner = GetOrCreateOwner(clean);
        owner.Levels[level] = new LevelCache(grid) { HasPublishedGrid = true };
    }

    internal static void RegisterPublishedLevelForTest(
        CleanSystem clean,
        ShopGame shop,
        DepthGame depth,
        int stage,
        string level,
        RobotFloorGrid grid
    )
    {
        OwnerCache owner = GetOrCreateOwner(clean);
        owner.Levels[level] = new LevelCache(grid)
        {
            HasPublishedGrid = true,
            ShopRef = new WeakReference<ShopGame>(shop),
            DepthRef = new WeakReference<DepthGame>(depth),
            Stage = stage,
        };
    }

    internal static IDisposable UseLoadingProviderForTest(Func<bool> provider)
    {
        Func<bool> previous = s_isLoadingProvider;
        s_isLoadingProvider = provider;
        return new LoadingProviderScope(previous);
    }

    internal static void WarmAllFloors(CleanSystem? clean)
    {
        if (clean == null || clean.g == null || clean.d == null || clean.grids == null)
        {
            return;
        }

        foreach (KeyValuePair<string, DirtGrid> pair in clean.grids)
        {
            if (pair.Value != null)
            {
                GetOrBuild(
                    clean,
                    clean.g,
                    clean.d,
                    pair.Key,
                    pair.Value,
                    allowSync: true,
                    refreshDynamic: true,
                    out _
                );
            }
        }
    }

    internal static bool IsFloorBuildPending(RobotVac robot)
    {
        if (RobotWorld.Current.TryGetInjectedFloorGrid(robot, out _, out bool injectedPending))
        {
            return injectedPending;
        }

        CleanSystem? clean = robot.sys;
        if (clean == null || clean.g == null || clean.d == null)
        {
            return false;
        }

        string level = robot.Level;
        if (
            !s_ownerCaches.TryGetValue(clean, out OwnerCache? owner)
            || !owner.Levels.TryGetValue(level, out LevelCache? cache)
        )
        {
            return false;
        }

        return cache.IsBuildPending;
    }

    internal static bool StepPendingBuild(RobotVac robot)
    {
        if (RobotWorld.Current.TryGetInjectedFloorGrid(robot, out _, out bool injectedPending))
        {
            return !injectedPending;
        }

        if (!IsFloorBuildPending(robot))
        {
            return true;
        }

        TryGetGrid(robot, out _, out bool building);
        return !building;
    }

    internal static bool TryGetGrid(RobotVac robot, out RobotFloorGrid? grid) =>
        TryGetGrid(robot, out grid, out _, allowSync: false, refreshDynamic: false);

    internal static bool TryGetGrid(
        RobotVac robot,
        out RobotFloorGrid? grid,
        out bool buildPending,
        bool allowSync = false,
        bool refreshDynamic = false
    )
    {
        if (RobotWorld.Current.TryGetInjectedFloorGrid(robot, out grid, out buildPending))
        {
            return !buildPending && grid != null;
        }

        buildPending = false;
        CleanSystem? clean = robot.sys;
        if (clean == null || clean.g == null || clean.d == null)
        {
            grid = null;
            return false;
        }

        string level = robot.Level;
        DirtGrid? dirtGrid = clean.Grid(level);
        if (dirtGrid == null)
        {
            if (s_ownerCaches.TryGetValue(clean, out OwnerCache? owner))
            {
                owner.Levels.Remove(level);
                owner.Budget.ClearLevel(level);
            }

            grid = null;
            return false;
        }

        grid = GetOrBuild(
            clean,
            clean.g,
            clean.d,
            level,
            dirtGrid,
            allowSync,
            refreshDynamic,
            out buildPending
        );
        return !buildPending && grid != null;
    }

    private static OwnerCache GetOrCreateOwner(CleanSystem clean)
    {
        if (s_ownerCaches.TryGetValue(clean, out OwnerCache? existing))
        {
            return existing;
        }

        var created = new OwnerCache();
        s_ownerCaches.Add(clean, created);
        TrackedOwners.Add(new WeakReference<CleanSystem>(clean));
        return created;
    }

    private static RobotFloorGrid? GetOrBuild(
        CleanSystem clean,
        ShopGame shop,
        DepthGame depth,
        string level,
        DirtGrid dirtGrid,
        bool allowSync,
        bool refreshDynamic,
        out bool buildPending
    )
    {
        buildPending = false;
        int stage = shop.state != null ? shop.state.stage : 1;
        int frame = RobotWorld.Current.FrameCount;
        OwnerCache owner = GetOrCreateOwner(clean);

        if (!owner.Levels.TryGetValue(level, out LevelCache? cache))
        {
            cache = new LevelCache(
                new RobotFloorGrid(dirtGrid.x0, dirtGrid.y0, dirtGrid.w, dirtGrid.h)
            );
            owner.Levels[level] = cache;
        }

        TrackDirtGridSource(owner, cache, dirtGrid);
        bool staticChanged =
            !cache.HasPublishedGrid || HasStaticCacheChanged(cache, shop, depth, stage, dirtGrid);
        if (staticChanged)
        {
            if (allowSync || s_isLoadingProvider())
            {
                cache.PendingBuild = null;
                cache.WaitingForBuildBudget = false;
                owner.Budget.ClearLevel(level);
                EnsureGridDimensions(cache, dirtGrid);
                RobotFloorStaticBuilder.RebuildSync(cache.Grid, shop, depth, level, stage);
                PublishStaticBuild(cache, cache.Grid, shop, depth, stage);
            }
            else if (
                !AdvanceIncrementalBuild(owner, cache, shop, depth, level, stage, dirtGrid, frame)
            )
            {
                buildPending = true;
                return null;
            }
            else
            {
                return cache.Grid;
            }
        }
        else if (cache.IsBuildPending)
        {
            // The stage reverted before its replacement grid was published.
            cache.PendingBuild = null;
            cache.WaitingForBuildBudget = false;
            owner.Budget.ClearLevel(level);
        }

        // Every consumer needs the frame's verified snapshot. An event can invalidate it
        // after the first consumer, including when a caller requests a freshness barrier.
        RefreshDynamicOverlayIfNeeded(
            owner,
            cache,
            depth,
            level,
            frame,
            staticChanged,
            refreshDynamic
        );
        return cache.Grid;
    }

    private static void TrackDirtGridSource(OwnerCache owner, LevelCache cache, DirtGrid dirtGrid)
    {
        bool sourceChanged =
            cache.DirtSource is not null && !ReferenceEquals(cache.DirtSource, dirtGrid);
        if (sourceChanged)
        {
            owner.Obstacles.Reset();
            cache.PendingBuild = null;
            cache.HasPublishedGrid = false;
            cache.Grid = new RobotFloorGrid(dirtGrid.x0, dirtGrid.y0, dirtGrid.w, dirtGrid.h);
        }

        cache.DirtSource = dirtGrid;
    }

    private sealed class OwnerCache
    {
        internal Dictionary<string, LevelCache> Levels { get; } = new(StringComparer.Ordinal);

        internal CooperativeFrameBudget Budget { get; } =
            new(RobotFloorStaticBuilder.DefaultFrameBudgetMs);

        internal RobotObstacleIndex Obstacles { get; } = new();
    }

    private sealed class LevelCache(RobotFloorGrid grid)
    {
        internal RobotFloorGrid Grid { get; set; } = grid;

        internal bool HasPublishedGrid { get; set; }

        internal RobotFloorStaticBuilder.PendingStaticBuild? PendingBuild { get; set; }

        internal bool WaitingForBuildBudget { get; set; }

        internal bool IsBuildPending => PendingBuild != null || WaitingForBuildBudget;

        internal WeakReference<ShopGame>? ShopRef { get; set; }

        internal WeakReference<DepthGame>? DepthRef { get; set; }

        internal int Stage { get; set; } = -1;

        internal DirtGrid? DirtSource { get; set; }

        internal RobotObstacleIndex.Publication Overlay { get; set; } = new();

        internal int LastBuildStepFrame { get; set; } = -1;
    }

    private sealed class LoadingProviderScope(Func<bool> previous) : IDisposable
    {
        public void Dispose() => s_isLoadingProvider = previous;
    }
}
