using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Exterior;
using Hshop.Game;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class RenderBudgetPatches
{
    private static float s_pipelineShadowDistance;
    private static float? s_restoreStockDistance;
    private static float s_writtenStockDistance;

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct NativeDistances(float Stock, float Small, float Batcher)
    {
        internal float Stock { get; } = Stock;
        internal float Small { get; } = Small;
        internal float Batcher { get; } = Batcher;
    }

    internal static void BeforeLateUpdate(HsRenderBudget __instance, out NativeDistances? __state)
    {
        __state = null;
        if (VisualRenderingModule.Admission?.IsOpen == false)
        {
            return;
        }

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        bool wasInside = IndoorBudgetLease.Active;
        IndoorBudgetLease.Update(
            urp,
            VisualRenderingModule.IndoorBudget?.Value == true && CameraInShop(__instance)
        );
        if (wasInside != IndoorBudgetLease.Active)
        {
            __instance.nextLightTick = 0f;
        }

        if (VisualRenderingModule.SmoothShadows?.Value != true)
        {
            RestoreShadows();
            return;
        }

        s_pipelineShadowDistance =
            urp != null ? urp.shadowDistance : QualitySettings.shadowDistance;
        __state = new NativeDistances(
            HsRenderBudget.StockShadowDistance,
            HsRenderBudget.SmallCasterDistance,
            StockBatcher.ShadowDistance
        );
        HsRenderBudget.StockShadowDistance = RenderBudgetPolicy.CasterDistance(
            __state.Value.Stock,
            s_pipelineShadowDistance
        );
        HsRenderBudget.SmallCasterDistance = RenderBudgetPolicy.CasterDistance(
            __state.Value.Small,
            s_pipelineShadowDistance
        );
    }

    private static bool CameraInShop(HsRenderBudget budget)
    {
        Camera? camera = ShopGame.Instance != null ? budget.Cam() : null;
        if (camera == null)
        {
            return false;
        }

        Vector3 position = camera.transform.position;
        Vector3 blender = HsAxes.ToBlender(position);
        Expansion owned = ShopStage.Owned;
        // The shipping glass projection boxes trace the street-facing room walls.
        if (blender.z is >= 0.1f and <= 2.8f)
        {
            return (blender.x is >= 0.2f and <= 6.4f && blender.y is >= 0.07f and <= 11.8f)
                || (
                    (owned & Expansion.Annex) != Expansion.None
                    && blender.x is >= 6.85f and <= 10.75f
                    && blender.y is >= 0.17f and <= 9.8f
                );
        }

        return (owned & Expansion.F2) != Expansion.None && InUpstairs(position, blender, owned);
    }

    private static bool InUpstairs(Vector3 position, Vector3 blender, Expansion owned)
    {
        if (
            (blender.y > HsBackBay.OldWallY && !HsBackBay.Contains(blender))
            || PlayerRescue.LockedAreaAt(position, owned) != null
        )
        {
            return false;
        }

        foreach (PlayerRescue.Area area in PlayerRescue.Locked)
        {
            if (area.needs == Expansion.F2 && area.Contains(blender))
            {
                return true;
            }
        }

        return false;
    }

    internal static Exception? AfterLateUpdate(
        NativeDistances? __state,
        Exception? __exception,
        bool __runOriginal
    )
    {
        if (__state is { } settings)
        {
            HsRenderBudget.StockShadowDistance = settings.Stock;
            HsRenderBudget.SmallCasterDistance = settings.Small;
            if (__exception is null && __runOriginal)
            {
                s_restoreStockDistance =
                    HsRenderBudget.Enabled && settings.Stock > 0f ? settings.Stock : -1f;
                s_writtenStockDistance = StockBatcher.ShadowDistance;
            }
            else
            {
                StockBatcher.ShadowDistance = settings.Batcher;
            }
        }

        return __exception;
    }

    internal static void RestoreShadows()
    {
        if (
            s_restoreStockDistance is float authored
            && StockBatcher.ShadowDistance.Equals(s_writtenStockDistance)
        )
        {
            StockBatcher.ShadowDistance = authored;
        }

        s_restoreStockDistance = null;
        s_pipelineShadowDistance = 0f;
    }

    internal static IEnumerable<CodeInstruction> Characters(IEnumerable<CodeInstruction> code) =>
        PatchInstructions.Rewrite(
            code,
            VisualRenderingModule.Admission,
            nameof(Characters),
            RewriteCharacters
        );

    private static List<CodeInstruction> RewriteCharacters(List<CodeInstruction> body)
    {
        var sqrMagnitude = AccessTools.DeclaredPropertyGetter(
            typeof(Vector3),
            nameof(Vector3.sqrMagnitude)
        );
        int index = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.opcode == OpCodes.Ldc_R4 && instruction.operand is 64f,
            "customer shadow distance squared"
        );
        PatchInstructions.Require(
            index > 0
                && index + 1 < body.Count
                && body[index - 1].Calls(sqrMagnitude)
                && body[index + 1].opcode == OpCodes.Clt,
            "customer shadow cutoff comparison"
        );
        PatchInstructions.InsertBefore(
            body,
            index + 1,
            PatchInstructions.Call(CustomerShadowDistanceSquared)
        );
        return body;
    }

    private static float CustomerShadowDistanceSquared(float authored)
    {
        float distance = RenderBudgetPolicy.CasterDistance(
            MathF.Sqrt(authored),
            s_pipelineShadowDistance
        );
        return distance * distance;
    }

    internal static IEnumerable<CodeInstruction> Lights(IEnumerable<CodeInstruction> code) =>
        PatchInstructions.Rewrite(
            code,
            VisualRenderingModule.Admission,
            nameof(Lights),
            RewriteLights
        );

    private static List<CodeInstruction> RewriteLights(List<CodeInstruction> body)
    {
        var getter = AccessTools.DeclaredPropertyGetter(
            typeof(UniversalRenderPipelineAsset),
            nameof(UniversalRenderPipelineAsset.shadowDistance)
        );
        int index = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(getter),
            "additional shadow selection distance"
        );
        PatchInstructions.InsertBefore(
            body,
            index + 1,
            PatchInstructions.Call(AdditionalShadowDistance)
        );
        return body;
    }

    private static float AdditionalShadowDistance(float authored) =>
        IndoorBudgetLease.Active ? RenderBudgetPolicy.AdditionalShadowDistance(authored) : authored;
}
