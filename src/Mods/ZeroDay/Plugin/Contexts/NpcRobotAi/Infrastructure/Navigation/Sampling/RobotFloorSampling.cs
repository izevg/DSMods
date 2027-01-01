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
    private const int StaticWallMask =
        Physics.DefaultRaycastLayers
        & ~((1 << HsLayers.Player) | (1 << HsLayers.Held) | (1 << HsLayers.Inspect));

    private const float StaticWallBoxCenterY = 0.12f;

    private const float StaticWallBoxHalfY = 0.085f;

    private const int SupportCellsPerCheck = 16;

    private const int WallBlocksPerCheck = 4;

    private static Collider[] s_wallHits = new Collider[32];

    private static bool StepSupportPhase(
        PendingStaticBuild build,
        long startTicks,
        long budgetTicks
    )
    {
        RobotFloorGrid grid = build.StagingGrid;
        bool didWork = false;
        while (build.NextSupportRow < grid.Height)
        {
            int colEnd = Math.Min(grid.Width, build.NextSupportCol + SupportCellsPerCheck);
            BuildFloorSupportRow(
                grid,
                build.Shop,
                build.View!,
                build.FloorY,
                build.NextSupportRow,
                build.NextSupportCol,
                colEnd
            );
            build.NextSupportCol = colEnd;
            if (build.NextSupportCol >= grid.Width)
            {
                build.NextSupportCol = 0;
                build.NextSupportRow++;
            }

            didWork = true;
            if (RobotWorld.Current.GetTimestamp() - startTicks >= budgetTicks)
            {
                break;
            }
        }

        if (build.NextSupportRow >= grid.Height)
        {
            build.Phase = BuildPhase.StaticWalls;
        }

        return didWork;
    }

    private static bool StepWallsPhase(PendingStaticBuild build, long startTicks, long budgetTicks)
    {
        RobotFloorGrid grid = build.StagingGrid;
        int blocksH = (grid.Height + 3) / 4;
        int blocksW = (grid.Width + 3) / 4;
        bool didWork = false;
        int lightBlocksSinceCheck = 0;
        while (build.NextWallBlockRow < blocksH)
        {
            bool scannedCells = MarkStaticWallBlock(
                grid,
                build.FloorY,
                build.NextWallBlockCol,
                build.NextWallBlockRow
            );
            build.NextWallBlockCol++;
            if (build.NextWallBlockCol >= blocksW)
            {
                build.NextWallBlockCol = 0;
                build.NextWallBlockRow++;
            }

            didWork = true;
            lightBlocksSinceCheck++;
            if (
                (scannedCells || lightBlocksSinceCheck >= WallBlocksPerCheck)
                && RobotWorld.Current.GetTimestamp() - startTicks >= budgetTicks
            )
            {
                break;
            }

            if (scannedCells || lightBlocksSinceCheck >= WallBlocksPerCheck)
            {
                lightBlocksSinceCheck = 0;
            }
        }

        if (build.NextWallBlockRow >= blocksH)
        {
            build.Phase = BuildPhase.StaticErosion;
        }

        return didWork;
    }

    private static void BuildFloorSupportRow(
        RobotFloorGrid grid,
        ShopGame shop,
        FloorPlanView view,
        float floorY,
        int cy,
        int startCol,
        int endColExclusive
    )
    {
        float py = grid.CentreY(cy);
        if (py <= 0.05f)
        {
            return;
        }

        for (int cx = startCol; cx < endColExclusive; cx++)
        {
            float px = grid.CentreX(cx);
            if (!view.Walkable(px, py))
            {
                continue;
            }

            Vector3 world = PlanSpace.ToUnity(px, py, floorY);
            if (
                shop.ShopInteriorContains(world + Vector3.up * 0.3f)
                && RobotClearance.TryFloorHeight(floorY, world, ignoreTransform: null, out _)
            )
            {
                grid.SetFloorSupport(cx, cy, true);
            }
        }
    }

    private static bool MarkStaticWallBlock(RobotFloorGrid grid, float floorY, int bx, int by)
    {
        int x0 = bx * 4;
        int x1 = Math.Min(grid.Width, x0 + 4);
        int y0 = by * 4;
        int y1 = Math.Min(grid.Height, y0 + 4);
        if (!BlockHasFloorSupport(grid, x0, y0, x1, y1))
        {
            return false;
        }

        Vector3 blockHalf = new(0.16f, StaticWallBoxHalfY, 0.16f);
        float bpx = grid.OriginX + (x0 + x1) * 0.5f * grid.CellSize;
        float bpy = grid.OriginY + (y0 + y1) * 0.5f * grid.CellSize;
        Vector3 blockWorld = PlanSpace.ToUnity(bpx, bpy, floorY + StaticWallBoxCenterY);
        if (!HasStaticWallOverlap(blockWorld, blockHalf))
        {
            return false;
        }

        Vector3 cellHalf = new(grid.CellSize * 0.5f, StaticWallBoxHalfY, grid.CellSize * 0.5f);
        for (int cy = y0; cy < y1; cy++)
        {
            for (int cx = x0; cx < x1; cx++)
            {
                if (!grid.HasFloorSupport(cx, cy))
                {
                    continue;
                }

                Vector3 cellWorld = PlanSpace.ToUnity(
                    grid.CentreX(cx),
                    grid.CentreY(cy),
                    floorY + StaticWallBoxCenterY
                );
                if (HasStaticWallOverlap(cellWorld, cellHalf))
                {
                    grid.SetStaticObstacle(cx, cy);
                }
            }
        }

        return true;
    }

    private static bool BlockHasFloorSupport(RobotFloorGrid grid, int x0, int y0, int x1, int y1)
    {
        for (int cy = y0; cy < y1; cy++)
        {
            for (int cx = x0; cx < x1; cx++)
            {
                if (grid.HasFloorSupport(cx, cy))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasStaticWallOverlap(Vector3 center, Vector3 halfExtents)
    {
        int count = OverlapWallBoxNonAlloc(center, halfExtents);
        for (int i = 0; i < count; i++)
        {
            Collider col = s_wallHits[i];
            if (IsStaticWallCollider(col))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsStaticWallCollider(Collider? col)
    {
        if (RobotClearance.IsIgnoredEntityCollider(col))
        {
            return false;
        }

        return col!.GetComponentInParent<DepthFixture>() == null
            && col.GetComponentInParent<Door>() == null
            && col.GetComponentInParent<Carryable>() == null
            && col.GetComponentInParent<StockBox>() == null
            && col.GetComponentInParent<ShelfItem>() == null
            && col.GetComponentInParent<Product>() == null;
    }

    private static int OverlapWallBoxNonAlloc(Vector3 center, Vector3 halfExtents)
    {
        while (true)
        {
            int count = Physics.OverlapBoxNonAlloc(
                center,
                halfExtents,
                s_wallHits,
                Quaternion.identity,
                StaticWallMask,
                QueryTriggerInteraction.Ignore
            );
            if (count < s_wallHits.Length || s_wallHits.Length >= 256)
            {
                return count;
            }

            s_wallHits = new Collider[Math.Min(s_wallHits.Length * 2, 256)];
        }
    }
}
