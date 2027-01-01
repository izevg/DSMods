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

    // Preserve native opt-outs. Add margin because the budget measures each
    // renderer or slot at one point and a caster can extend closer to the camera.
    public static float CasterDistance(float authored, float pipelineDistance) =>
        authored > 0 && float.IsFinite(pipelineDistance) && pipelineDistance > 0
            ? MathF.Max(authored, pipelineDistance * 1.25f)
            : authored;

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

    public static float AdditionalShadowDistance(float authored) => MathF.Min(authored, 12f);
}
