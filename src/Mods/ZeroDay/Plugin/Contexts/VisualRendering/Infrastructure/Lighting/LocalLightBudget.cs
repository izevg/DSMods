using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using DojinshiShop.ZeroDay.Domain.VisualRendering.Portals;
using HarmonyLib;
using Hshop.Build;
using Hshop.UI.ViewModels;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class LocalLightBudget
{
    private const float ExteriorOcclusionHoldSeconds = 0.35f;

    private static readonly Dictionary<UniversalAdditionalLightData, ShadowTierHistory> s_tiers =
    [];
    private static Camera? s_camera;
    private static Vector3 s_previousPosition;
    private static Vector3 s_previousForward;
    private static bool s_previousBoundaryVisible = true;
    private static float s_exteriorOccludedSince = -1f;

    internal static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code) =>
        PatchInstructions.Rewrite(
            code,
            VisualRenderingModule.Admission,
            nameof(LocalLightBudget),
            Rewrite
        );

    private static List<CodeInstruction> Rewrite(List<CodeInstruction> code)
    {
        var pins = AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Pins));
        int pinCall = PatchInstructions.RequireSingle(
            code,
            c => c.Calls(pins),
            "light ranking before pins"
        );
        RewriteTierComparison(code);
        InsertTierAllocation(code);
        PatchInstructions.InsertBefore(
            code,
            pinCall,
            [
                new(OpCodes.Ldarg_0),
                new(OpCodes.Ldarg_1),
                new(OpCodes.Ldarg_2),
                PatchInstructions.Call(FilterRanked),
            ]
        );
        return code;
    }

    private static void InsertTierAllocation(List<CodeInstruction> code)
    {
        var tierTiles = AccessTools.DeclaredMethod(typeof(HsRenderBudget), "TierTiles");
        var clear = AccessTools.DeclaredMethod(
            typeof(HashSet<Light>),
            nameof(HashSet<Light>.Clear)
        );
        int tierTilesCall = PatchInstructions.RequireSingle(
            code,
            c => c.Calls(tierTiles),
            "fading light tile calculation"
        );
        int clearCall = PatchInstructions.RequireSingle(
            code,
            c => c.Calls(clear),
            "light selection before tier writes"
        );
        PatchInstructions.Require(
            tierTilesCall >= 3
                && code[tierTilesCall - 3].LoadsLocal()
                && code[tierTilesCall - 2].LoadsLocal()
                && code[tierTilesCall - 1].LoadsLocal()
                && clearCall >= 7
                && code[clearCall - 7].LoadsLocal()
                && code[clearCall - 6].LoadsLocal()
                && code[clearCall - 5].opcode == OpCodes.Add
                && code[clearCall - 4].LoadsLocal()
                && code[clearCall - 3].opcode is var branch
                && (branch == OpCodes.Bgt || branch == OpCodes.Bgt_S),
            "atlas tile overflow check"
        );
        int freshTrimStart = FindFreshTrimStart(code, tierTilesCall, clearCall);
        CodeInstruction activeLoc = code[clearCall - 7];
        PatchInstructions.InsertBefore(
            code,
            freshTrimStart,
            [
                new(OpCodes.Ldarg_0),
                new(OpCodes.Ldarg_2),
                new(OpCodes.Ldarg_S, (byte)4),
                CloneLoad(code[tierTilesCall - 3]),
                CloneLoad(code[tierTilesCall - 2]),
                CloneLoad(code[tierTilesCall - 1]),
                CloneLoad(code[clearCall - 4]),
                CloneLoad(code[clearCall - 6]),
                CloneLoad(activeLoc),
                PatchInstructions.Call(AllocateTiers),
                StoreLocal(activeLoc),
            ]
        );
    }

    private static int FindFreshTrimStart(
        List<CodeInstruction> code,
        int tierTilesCall,
        int clearCall
    )
    {
        var freshField = AccessTools.DeclaredField(typeof(HsRenderBudget), "fresh");
        var freshCount = AccessTools.DeclaredPropertyGetter(
            typeof(List<int>),
            nameof(List<int>.Count)
        );
        return PatchInstructions.RequireSingle(
            code,
            (i, c) =>
                i > tierTilesCall
                && i + 2 < clearCall
                && c.opcode == OpCodes.Ldarg_0
                && code[i + 1].LoadsField(freshField)
                && code[i + 2].Calls(freshCount),
            "fresh light overflow trim"
        );
    }

    private static CodeInstruction CloneLoad(CodeInstruction load) =>
        new(load.opcode, load.operand);

    private static CodeInstruction StoreLocal(CodeInstruction load)
    {
        if (load.opcode == OpCodes.Ldloc_0)
            return new(OpCodes.Stloc_0);
        if (load.opcode == OpCodes.Ldloc_1)
            return new(OpCodes.Stloc_1);
        if (load.opcode == OpCodes.Ldloc_2)
            return new(OpCodes.Stloc_2);
        if (load.opcode == OpCodes.Ldloc_3)
            return new(OpCodes.Stloc_3);
        if (load.opcode == OpCodes.Ldloc_S)
            return new(OpCodes.Stloc_S, load.operand);
        return new(OpCodes.Stloc, load.operand);
    }

    private static void RewriteTierComparison(List<CodeInstruction> code)
    {
        var compare = AccessTools.DeclaredPropertyGetter(
            typeof(UniversalAdditionalLightData),
            nameof(UniversalAdditionalLightData.additionalLightsShadowResolutionTier)
        );
        var write = AccessTools.DeclaredMethod(
            typeof(HsRenderBudget),
            nameof(HsRenderBudget.SetShadowTier)
        );
        int readCall = PatchInstructions.RequireSingle(
            code,
            c => c.Calls(compare),
            "selected light tier comparison"
        );
        int writeCall = PatchInstructions.RequireSingle(
            code,
            c => c.Calls(write),
            "selected light tier write"
        );
        PatchInstructions.Require(
            readCall + 2 < writeCall
                && code[readCall + 1].opcode.Name?.StartsWith("ldloc", StringComparison.Ordinal)
                    == true
                && code[readCall + 2].opcode is var branch
                && (branch == OpCodes.Beq || branch == OpCodes.Beq_S),
            "selected light tier comparison branch"
        );
        code[writeCall].operand = AccessTools.DeclaredMethod(
            typeof(LocalLightBudget),
            nameof(WriteTier)
        );
        code[readCall + 2].opcode = OpCodes.Brfalse;
        PatchInstructions.InsertBefore(code, readCall + 2, PatchInstructions.Call(TierDiffers));
        PatchInstructions.InsertBefore(code, readCall, new CodeInstruction(OpCodes.Dup));
    }

    private static int ReadTier(UniversalAdditionalLightData data) =>
        data.additionalLightsShadowResolutionTier;

    private static bool FilterSupported => VisualRenderingModule.Admission?.IsOpen == true;

    internal static void RefreshView(HsRenderBudget budget, Camera camera)
    {
        if (!FilterSupported || !IndoorBudgetLease.Active || !HsRenderBudget.Enabled)
        {
            return;
        }

        Transform pose = camera.transform;
        Vector3 eye = pose.position;
        PortalView portals = WorldRenderScope.EvaluatePortals(eye);
        if (
            camera == s_camera
            && portals.Boundary == s_previousBoundaryVisible
            && (s_previousPosition - eye).sqrMagnitude <= 0.25f
            && Vector3.Dot(s_previousForward, pose.forward) >= 0.965f
        )
        {
            return;
        }

        budget.nextLightTick = budget.budgetClock + 0.25f;
        budget.Lights(camera, eye, HsRenderBudget.ShadowFocus(pose), budget.budgetClock);
    }

    internal static void FilterRanked(HsRenderBudget budget, Camera camera, Vector3 eye)
    {
        if (!FilterSupported || !HsRenderBudget.Enabled || !WorldRenderScope.IsWorldCamera(camera))
        {
            return;
        }

        WorldRenderScope.ReadFrustum(camera);
        PortalView portals = WorldRenderScope.EvaluatePortals(eye);
        bool excludeExterior = ShouldExcludeExteriorLights(portals, budget.budgetClock);
        Vector3 forward = camera.transform.forward;
        float movement = camera == s_camera ? Vector3.Distance(s_previousPosition, eye) : 0f;
        float turn = camera == s_camera ? Vector3.Distance(s_previousForward, forward) : 0f;
        s_camera = camera;
        s_previousPosition = eye;
        s_previousForward = forward;
        s_previousBoundaryVisible = portals.Boundary;
        for (int i = budget.ranked.Count - 1; i >= 0; i--)
        {
            Light light = budget.lights[budget.ranked[i].i].l;
            if (light == null || light.type is not (LightType.Spot or LightType.Point))
            {
                continue;
            }

            if (excludeExterior && IsExteriorLight(light))
            {
                budget.ranked.RemoveAt(i);
                continue;
            }

            Transform pose = light.transform;
            float margin =
                VisibilityGeometry.Margin
                + movement
                + turn * (Vector3.Distance(eye, pose.position) + light.range);
            float angle =
                light.type == LightType.Spot ? light.spotAngle * (Mathf.Deg2Rad * 0.5f) : 0f;
            if (
                !VisibilityGeometry.LightIntersects(
                    WorldRenderScope.Frustum,
                    WorldRenderScope.Point(pose.position),
                    light.range,
                    WorldRenderScope.Point(pose.forward),
                    angle,
                    margin
                )
            )
            {
                budget.ranked.RemoveAt(i);
            }
        }
    }

    private static bool ShouldExcludeExteriorLights(PortalView portals, float now)
    {
        if (!IndoorBudgetLease.Active || portals.Street || portals.Boundary)
        {
            s_exteriorOccludedSince = -1f;
            return false;
        }

        if (s_exteriorOccludedSince < 0f || now < s_exteriorOccludedSince)
        {
            s_exteriorOccludedSince = now;
            return false;
        }

        return now - s_exteriorOccludedSince >= ExteriorOcclusionHoldSeconds;
    }

    internal static bool IsExteriorLight(Light light) =>
        light != null && HasExteriorAncestor(light.transform);

    private static bool HasExteriorAncestor(Transform? current)
    {
        while (current != null)
        {
            if (IsExteriorGroupName(current.name))
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private static bool IsExteriorGroupName(string? name) =>
        string.Equals(name, "Exterior", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "AlleyLights", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "ShopSpills", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "world_exterior", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "world_street", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "StreetProps", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "StreetBuildings", StringComparison.OrdinalIgnoreCase);

    internal static int AllocateTiers(
        HsRenderBudget budget,
        Vector3 eye,
        float now,
        int hiT,
        int medT,
        int lowT,
        int atlasTiles,
        int fadingTiles,
        int currentTiles
    )
    {
        if (!IndoorBudgetLease.Active || HsQuality.Current != QualityPreset.High)
        {
            s_tiers.Clear();
            return currentTiles;
        }

        UniversalAdditionalLightData? highOwner = PreviousHigh(budget, now);
        bool highAvailable = highOwner == null;
        budget.sharpSet.Clear();
        ClearLowSetTiers(budget);
        foreach ((int i, _) in budget.ranked)
        {
            if (SelectedSpot(budget, i) is not { } data)
            {
                continue;
            }

            ShadowTierHistory? history = s_tiers.TryGetValue(data, out ShadowTierHistory old)
                ? old
                : null;
            Vector3 position = budget.lights[i].l.transform.position;
            ShadowTierHistory next = ShadowTierHistory.Select(
                history,
                Vector3.Distance(eye, position),
                highAvailable || data == highOwner,
                now
            );
            s_tiers[data] = next;
            if (next.Tier == 2)
            {
                budget.sharpSet.Add(i);
                highAvailable = false;
            }
        }

        int activeTiles = CountActiveTiles(budget, hiT, medT, lowT);
        return TrimOverflowFresh(budget, hiT, medT, lowT, atlasTiles, fadingTiles, activeTiles);
    }

    private static int CountActiveTiles(HsRenderBudget budget, int hiT, int medT, int lowT)
    {
        int activeTiles = 0;
        foreach (int index in budget.keep)
        {
            activeTiles += KeepTiles(budget, index, hiT, medT, lowT);
        }

        return activeTiles;
    }

    private static int TrimOverflowFresh(
        HsRenderBudget budget,
        int hiT,
        int medT,
        int lowT,
        int atlasTiles,
        int fadingTiles,
        int activeTiles
    )
    {
        if (!HsRenderBudget.Enabled || activeTiles + fadingTiles <= atlasTiles)
        {
            return activeTiles;
        }

        for (int i = budget.fresh.Count - 1; i >= 0 && activeTiles + fadingTiles > atlasTiles; i--)
        {
            int dropped = budget.fresh[i];
            budget.fresh.RemoveAt(i);
            if (!budget.keep.Remove(dropped))
            {
                continue;
            }

            activeTiles -= KeepTiles(budget, dropped, hiT, medT, lowT);
            budget.lowSet.Remove(dropped);
            budget.sharpSet.Remove(dropped);
        }

        return activeTiles;
    }

    private static void ClearLowSetTiers(HsRenderBudget budget)
    {
        foreach (int index in budget.lowSet)
        {
            Light light = budget.lights[index].l;
            if (
                light != null
                && light.type == LightType.Spot
                && light.TryGetComponent(out UniversalAdditionalLightData data)
            )
            {
                s_tiers.Remove(data);
            }
        }
    }

    private static int KeepTiles(HsRenderBudget budget, int index, int hiT, int medT, int lowT)
    {
        Light light = budget.lights[index].l;
        if (light.type == LightType.Point)
        {
            return 6 * medT;
        }

        if (budget.lowSet.Contains(index))
        {
            return lowT;
        }

        if (
            light.type == LightType.Spot
            && light.TryGetComponent(out UniversalAdditionalLightData data)
            && s_tiers.TryGetValue(data, out ShadowTierHistory state)
        )
        {
            return state.Tier == 2 ? hiT : (state.Tier == 1 ? medT : lowT);
        }

        return budget.sharpSet.Contains(index) ? hiT : medT;
    }

    private static UniversalAdditionalLightData? PreviousHigh(HsRenderBudget budget, float now)
    {
        foreach ((int i, _) in budget.ranked)
        {
            if (
                SelectedSpot(budget, i) is { } data
                && s_tiers.TryGetValue(data, out ShadowTierHistory state)
                && state.Tier == 2
                && now - state.Seen <= 1f
            )
            {
                return data;
            }
        }

        return null;
    }

    private static UniversalAdditionalLightData? SelectedSpot(HsRenderBudget budget, int index)
    {
        Light light = budget.lights[index].l;
        return
            budget.keep.Contains(index)
            && !budget.lowSet.Contains(index)
            && light.type == LightType.Spot
            && light.TryGetComponent(out UniversalAdditionalLightData data)
            && ReadTier(data) is >= 0 and <= 2
            ? data
            : null;
    }

    private static bool TierDiffers(UniversalAdditionalLightData data, int current, int authored) =>
        current != DesiredTier(data, authored);

    internal static int DesiredTier(UniversalAdditionalLightData data, int authored)
    {
        int current = ReadTier(data);
        if (current is < 0 or > 2)
        {
            return current;
        }

        if (authored == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow)
        {
            return authored;
        }

        return s_tiers.TryGetValue(data, out ShadowTierHistory state) ? state.Tier : authored;
    }

    private static void WriteTier(UniversalAdditionalLightData data, int authored) =>
        HsRenderBudget.SetShadowTier(data, DesiredTier(data, authored));

    internal static void Reset()
    {
        s_camera = null;
        s_tiers.Clear();
        s_previousBoundaryVisible = true;
        s_exteriorOccludedSince = -1f;
    }
}
