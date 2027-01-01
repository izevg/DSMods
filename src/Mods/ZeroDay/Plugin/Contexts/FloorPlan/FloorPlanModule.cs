using System;
using System.Reflection;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop.Game.Depth;
using GameFloorPlan = Hshop.Game.Depth.FloorPlan;

namespace DojinshiShop.ZeroDay.Contexts.FloorPlan;

public sealed class FloorPlanModule : IModModule
{
    private static PatchAdmission? s_admission;
    private static ConfigEntry<bool>? s_landing;
    private static ConfigEntry<bool>? s_doorways;
    private static ConfigEntry<bool>? s_shopFront;

    public string Id => "FloorPlanSafeAreas";

    public string Description =>
        "Correct the second-floor stair landing and first-floor entrance clearances.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config)
    {
        s_landing = config.Bind(
            Id,
            "StairLanding",
            true,
            "Close the second-floor landing seam and trim its keep-out."
        );
        s_doorways = config.Bind(
            Id,
            "MainDoorways",
            true,
            "Align the front and street door keep-outs."
        );
        s_shopFront = config.Bind(
            Id,
            "ShopFront",
            true,
            "Trim the keep-out along the shop front glass."
        );
    }

    public PatchPlan CreatePatchPlan()
    {
        MethodInfo parse =
            AccessTools.Method(
                typeof(GameFloorPlan),
                nameof(GameFloorPlan.Parse),
                new[] { typeof(string) }
            )
            ?? throw new MissingMethodException(
                typeof(GameFloorPlan).FullName,
                nameof(GameFloorPlan.Parse)
            );
        MethodInfo defaults =
            AccessTools.Method(
                typeof(GameFloorPlan),
                nameof(GameFloorPlan.Defaults),
                Type.EmptyTypes
            )
            ?? throw new MissingMethodException(
                typeof(GameFloorPlan).FullName,
                nameof(GameFloorPlan.Defaults)
            );

        var plan = new PatchPlan(static admission => s_admission = admission);
        plan.Patch(parse, postfix: new HarmonyMethod(typeof(FloorPlanModule), nameof(AfterParse)));
        plan.Patch(
            defaults,
            postfix: new HarmonyMethod(typeof(FloorPlanModule), nameof(AfterDefaults))
        );
        return plan;
    }

    public void Activate(TeardownScope scope) { }

    private static void AfterParse(GameFloorPlan? __result)
    {
        if (__result?.data != null)
        {
            AfterDefaults(__result.data);
        }
    }

    private static void AfterDefaults(FloorPlanData? __result)
    {
        if (s_admission?.IsOpen == false || __result == null)
        {
            return;
        }

        FloorPlanSafeAreas.Normalize(
            __result,
            s_landing?.Value == true,
            s_doorways?.Value == true,
            s_shopFront?.Value == true
        );
    }
}
