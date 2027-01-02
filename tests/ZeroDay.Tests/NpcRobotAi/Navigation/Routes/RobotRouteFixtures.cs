using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

internal static class RobotRouteFixtures
{
    internal static RobotFloorGrid BuildOpenRectGrid(
        float originX,
        float originY,
        int width,
        int height,
        float chassisRadius = RobotFloorGrid.DefaultChassisRadius
    )
    {
        var grid = new RobotFloorGrid(
            originX,
            originY,
            width,
            height,
            chassisRadius: chassisRadius
        );
        grid.BeginStaticBuild();
        for (int cy = 0; cy < height; cy++)
        {
            for (int cx = 0; cx < width; cx++)
            {
                grid.SetFloorSupport(cx, cy, true);
            }
        }

        grid.FinalizeStaticErosion();
        return grid;
    }

    internal static (float[] Dirt, bool[] Floor, int BlocksW, int BlocksH) CreateCleanDirtArrays(
        RobotFloorGrid grid
    )
    {
        float[] dirt = new float[grid.CellCount];
        bool[] floor = new bool[grid.CellCount];
        for (int cy = 0; cy < grid.Height; cy++)
        {
            for (int cx = 0; cx < grid.Width; cx++)
            {
                floor[grid.Index(cx, cy)] = grid.HasFloorSupport(cx, cy);
            }
        }

        return (dirt, floor, (grid.Width + 3) / 4, (grid.Height + 3) / 4);
    }

    internal static void FillBlockDirt(
        RobotFloorGrid grid,
        float[] dirt,
        int bx,
        int by,
        float value
    )
    {
        int x0 = bx * 4;
        int y0 = by * 4;
        int x1 = Math.Min(grid.Width, x0 + 4);
        int y1 = Math.Min(grid.Height, y0 + 4);
        for (int cy = y0; cy < y1; cy++)
        {
            for (int cx = x0; cx < x1; cx++)
            {
                if (grid.HasFloorSupport(cx, cy))
                {
                    dirt[grid.Index(cx, cy)] = value;
                }
            }
        }
    }
}
