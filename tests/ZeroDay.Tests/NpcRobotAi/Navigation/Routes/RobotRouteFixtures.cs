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
        int height
    )
    {
        var grid = new RobotFloorGrid(originX, originY, width, height);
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
}
