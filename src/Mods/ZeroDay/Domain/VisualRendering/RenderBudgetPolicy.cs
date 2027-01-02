using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering;

[StructLayout(LayoutKind.Auto)]
public readonly record struct IndoorBudget(
    int AtlasResolution,
    int LightsPerObject,
    int ShadowSlots,
    int MovingReflectionInterval,
    int StillReflectionInterval
)
{
    public int AtlasResolution { get; } = AtlasResolution;
    public int LightsPerObject { get; } = LightsPerObject;
    public int ShadowSlots { get; } = ShadowSlots;
    public int MovingReflectionInterval { get; } = MovingReflectionInterval;
    public int StillReflectionInterval { get; } = StillReflectionInterval;
}

public static class RenderBudgetPolicy
{
    private const int IndoorShadowSlotLimit = 4;

    public static float StockDistance(float authored) => MathF.Min(authored, 4f);

    public static float SmallCasterDistance(float authored) => MathF.Min(authored, 6f);

    public static float IndoorShadowDistance(float authored, float secondsInside) =>
        authored
        + (MathF.Min(authored, 16f) - authored) * Math.Clamp(secondsInside / 0.75f, 0f, 1f);

    public static IndoorBudget InRoom(IndoorBudget authored) =>
        new(
            Math.Min(authored.AtlasResolution, 4096),
            Math.Min(authored.LightsPerObject, 6),
            authored.ShadowSlots < 0
                ? IndoorShadowSlotLimit
                : Math.Min(authored.ShadowSlots, IndoorShadowSlotLimit),
            Math.Max(authored.MovingReflectionInterval, 8),
            Math.Max(authored.StillReflectionInterval, 8)
        );
}
