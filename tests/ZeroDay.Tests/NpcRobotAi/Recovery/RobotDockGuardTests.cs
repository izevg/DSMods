using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotDockGuardTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void BlocksOnlyMovesOfDocksWithAnActiveRobot(
        bool isDock,
        bool hasActiveRobot,
        bool expected
    )
    {
        bool blocked = RobotDockGuard.ShouldBlockMove(isDock, hasActiveRobot);

        Assert.Equal(expected, blocked);
    }

    [Theory]
    [InlineData("Cleaning", "1F", "2F", true)]
    [InlineData("Returning", "1F", "2F", true)]
    [InlineData("Leaving", "2F", "1F", true)]
    [InlineData("Cleaning", "1F", "1F", false)]
    [InlineData("Docked", "1F", "2F", false)]
    [InlineData("Docking", "1F", "2F", false)]
    [InlineData(null, "1F", "2F", true)]
    [InlineData("", "1F", "2F", true)]
    [InlineData(null, "2F", "2F", false)]
    [InlineData("", "2F", "2F", false)]
    public void RecoversOnlyNonHomeCrossFloorSavedPoses(
        string? savedState,
        string savedLevel,
        string dockLevel,
        bool expected
    )
    {
        bool recover = RobotDockGuard.ShouldRecoverCrossFloorRestore(
            savedState,
            savedLevel,
            dockLevel
        );

        Assert.Equal(expected, recover);
    }

    [Theory]
    [InlineData(1.0f, 3.30f, 3.30f, true)]
    [InlineData(0.98f, 3.324f, 3.30f, true)]
    [InlineData(0.98f, 3.276f, 3.30f, true)]
    [InlineData(0.792f, 3.2719f, 3.30f, false)]
    [InlineData(0.979f, 3.30f, 3.30f, false)]
    [InlineData(1.0f, 3.2719f, 3.30f, false)]
    [InlineData(1.0f, 3.326f, 3.30f, false)]
    [InlineData(1.0f, 0.10f, 0.10f, true)]
    public void FlatFloorSupportRejectsRampsAndExcessiveElevationDrop(
        float normalY,
        float hitY,
        float floorY,
        bool expected
    )
    {
        bool supported = RobotDockGuard.IsFlatFloorSupport(normalY, hitY, floorY);

        Assert.Equal(expected, supported);
    }

    [Theory]
    [InlineData("Returning", true)]
    [InlineData("Cleaning", false)]
    [InlineData("Docked", false)]
    [InlineData("Docking", false)]
    [InlineData(null, false)]
    public void PreservesReturningIntentOnlyForReturningSaves(string? savedState, bool expected)
    {
        bool preserve = RobotDockGuard.ShouldPreserveReturningRestore(savedState);

        Assert.Equal(expected, preserve);
    }
}
