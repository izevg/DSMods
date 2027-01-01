using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class ArrivalTests
{
    [Theory]
    [InlineData(0.25f, 0f, 0f, true)]
    [InlineData(0.4f, 0f, 0f, true)]
    [InlineData(0.249f, 0.1f, 0f, false)]
    [InlineData(0.39f, 0.11f, 0f, false)]
    [InlineData(0f, 0.3f, 0f, false)]
    public void StaffNudgeRequiresPlanarProgressAndRemainsLocal(
        float x,
        float y,
        float z,
        bool expected
    )
    {
        Vector3 offset = new(x, y, z);

        bool allowed = Arrival.IsLocalStaffNudge(offset);

        Assert.Equal(expected, allowed);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, 0.44f, true)]
    [InlineData(0.44f, 0f, 0f, 0.44f, true)]
    [InlineData(1.3f, 0f, 0f, 0.44f, false)]
    [InlineData(0.35f, 0.2f, 0f, 0.38f, false)]
    [InlineData(0.1f, 0.36f, 0f, 0.44f, false)]
    [InlineData(0f, -3.2f, 0f, 0.44f, false)]
    public void RequiresActualThreeDimensionalProximityToCurrentWorkPoint(
        float x,
        float y,
        float z,
        float tolerance,
        bool expected
    )
    {
        Vector3 offset = new(x, y, z);

        bool arrived = Arrival.AtWorkPoint(offset, tolerance);

        Assert.Equal(expected, arrived);
    }

    [Theory]
    [InlineData(0.86f, 0f, 0f, 0.15f, true)]
    [InlineData(0.95f, 0f, 0f, 0.15f, false)]
    [InlineData(0.95f, 0f, 0f, 0.25f, true)]
    [InlineData(0.7f, 0f, 0.7f, 0.15f, false)]
    [InlineData(0.85f, 0.3f, 0f, 0.15f, true)]
    [InlineData(0.1f, 3.2f, 0f, 0.15f, false)]
    public void ChecksActualQueueSpotDistanceAndHeightWithNativeArrivalMargin(
        float x,
        float y,
        float z,
        float tolerance,
        bool expected
    )
    {
        Vector3 offset = new(x, y, z);

        bool arrived = Arrival.AtQueuePoint(offset, tolerance);

        Assert.Equal(expected, arrived);
    }
}
