using System;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static class RobotDockGuard
{
    public const string DockBusyEn = "Wait for the robot vacuum to dock first";
    public const string DockBusyJa = "ロボット掃除機がドックに戻るまで待ってください";

    public const float MinFlatFloorNormalY = 0.98f;
    public const float MaxFlatFloorHeightError = 0.025f;
    public const float FloorHoverOffset = 0.001f;

    public static bool ShouldBlockMove(bool isDock, bool hasActiveRobot) =>
        isDock && hasActiveRobot;

    public static bool IsHomeState(string? savedState) =>
        string.Equals(savedState, "Docked", StringComparison.Ordinal)
        || string.Equals(savedState, "Docking", StringComparison.Ordinal);

    public static bool ShouldPreserveReturningRestore(string? savedState) =>
        string.Equals(savedState, "Returning", StringComparison.Ordinal);

    public static bool IsFlatFloorSupport(float hitNormalY, float hitY, float floorY) =>
        hitNormalY >= MinFlatFloorNormalY && MathF.Abs(hitY - floorY) <= MaxFlatFloorHeightError;

    public static bool ShouldRecoverCrossFloorRestore(
        string? savedState,
        string? savedLevel,
        string? dockLevel
    )
    {
        if (string.IsNullOrEmpty(savedLevel) || string.IsNullOrEmpty(dockLevel))
        {
            return false;
        }

        if (IsHomeState(savedState))
        {
            return false;
        }

        return !string.Equals(savedLevel, dockLevel, StringComparison.Ordinal);
    }
}
