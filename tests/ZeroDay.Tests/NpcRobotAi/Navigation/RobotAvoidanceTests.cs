using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotAvoidanceTests
{
    [Theory]
    [InlineData(0.03f, 0f, 0.3f, true)]
    [InlineData(0.11f, 0.24f, 0.3f, true)]
    [InlineData(0.14f, 0.25f, 0.3f, true)]
    [InlineData(0.141f, 0f, 0.3f, false)]
    [InlineData(0f, 0.251f, 0.3f, false)]
    [InlineData(0f, -0.251f, 0.3f, false)]
    [InlineData(0f, 0f, 0.6f, true)]
    [InlineData(0f, -0.25f, 0.71f, true)]
    [InlineData(0f, 0f, 0.75f, false)]
    [InlineData(0f, 0f, -0.15f, false)]
    public void AllowsTheDockCarveExceptionOnlyInTheActualParkLane(
        float x,
        float y,
        float z,
        bool expected
    )
    {
        Vector3 fromPark = new(x, y, z);
        Vector3 exitFromPark = new(0f, 0f, 0.6f);

        bool inLane = RobotAvoidance.InDockLane(fromPark, exitFromPark);

        Assert.Equal(expected, inLane);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.6f)]
    public void APlanarCollapsedParkLaneDoesNotAllowTheCarveException(float height)
    {
        Vector3 fromPark = Vector3.Zero;
        Vector3 exitFromPark = new(0f, height, 0f);

        bool inLane = RobotAvoidance.InDockLane(fromPark, exitFromPark);

        Assert.False(inLane);
    }

    [Fact]
    public void DockLaneUsesTheHeightAlongItsPlanarSegment()
    {
        Vector3 fromPark = new(0.06f, 0.33f, 0.3f);
        Vector3 exitFromPark = new(0f, 0.18f, 0.6f);

        bool inLane = RobotAvoidance.InDockLane(fromPark, exitFromPark);

        Assert.True(inLane);
    }

    [Theory]
    [InlineData(0.07f, 0.25f, 0f, true)]
    [InlineData(0.071f, 0f, 0f, false)]
    [InlineData(0.05f, 0f, 0.05f, false)]
    [InlineData(0f, -0.251f, 0f, false)]
    public void ReturnCornerUsesSeparateExitDistanceAndHeightLimits(
        float x,
        float y,
        float z,
        bool expected
    )
    {
        Vector3 fromExit = new(x, y, z);

        bool atExit = RobotAvoidance.AtDockExit(fromExit);

        Assert.Equal(expected, atExit);
    }

    [Fact]
    public void DockLaneIncludesArrivalAtTheFarthestAcceptedReturnCorner()
    {
        Vector3 exitFromPark = new(0f, 0f, 0.6f);
        Vector3 finalCorner = exitFromPark + new Vector3(0f, 0.25f, 0.07f);
        Vector3 robot = finalCorner + new Vector3(0f, 0f, RobotAvoidance.FinalCornerReach);

        bool inLane = RobotAvoidance.InDockLane(robot, exitFromPark);

        Assert.True(inLane);
    }

    [Theory]
    [InlineData(0.06f, 0.2f, 0f, true)]
    [InlineData(0.061f, 0f, 0f, false)]
    [InlineData(0.045f, 0f, 0.045f, false)]
    public void WalkableSnapChecksPlanarErrorIndependentlyOfHeight(
        float x,
        float y,
        float z,
        bool expected
    )
    {
        Vector3 snapOffset = new(x, y, z);

        bool withinPlanarTolerance = RobotAvoidance.WithinPlanarDistance(snapOffset, 0.06f);

        Assert.Equal(expected, withinPlanarTolerance);
    }
}
