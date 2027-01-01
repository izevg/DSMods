using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

public sealed class VisualRenderingModule : IModModule
{
    internal static PatchAdmission? Admission { get; private set; }
    internal static ConfigEntry<bool>? SmoothShadows { get; set; }
    internal static ConfigEntry<bool>? DarkenSky { get; set; }
    internal static ConfigEntry<bool>? IndoorBudget { get; set; }

    public string Id => "VisualRendering";
    public string Description =>
        "Smooth stock shadows, darken night skies and limit indoor rendering cost.";
    public bool DefaultEnabled => true;

    public void Bind(IModConfig config)
    {
        SmoothShadows = config.Bind(
            Id,
            "SmoothStockShadows",
            true,
            new ConfigDescription(
                "Use the render pipeline shadow fade for stock, props and customers."
            )
        );
        DarkenSky = config.Bind(
            Id,
            "DarkenNightSky",
            true,
            new ConfigDescription(
                "Reduce skybox exposure and HDRI contribution as the night palette blends in."
            )
        );
        IndoorBudget = config.Bind(
            Id,
            "IndoorRenderBudget",
            true,
            new ConfigDescription(
                "Limit additional-light shadows and reflection frequency while the camera is indoors."
            )
        );
    }

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => Admission = admission);
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.LateUpdate)),
            prefix: new HarmonyMethod(
                typeof(RenderBudgetPatches),
                nameof(RenderBudgetPatches.BeforeLateUpdate)
            ),
            finalizer: new HarmonyMethod(
                typeof(RenderBudgetPatches),
                nameof(RenderBudgetPatches.AfterLateUpdate)
            )
        );
        plan.Transpile(
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Characters)),
            RenderBudgetPatches.Characters
        );
        plan.Transpile(
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Lights)),
            RenderBudgetPatches.Lights
        );
        plan.Postfix(
            AccessTools.DeclaredMethod(typeof(HsTimeOfDay), nameof(HsTimeOfDay.Apply)),
            NightSkyPatch.AfterApply
        );
        return plan;
    }

    public void Activate(TeardownScope scope)
    {
        scope.Register(NightSkyPatch.Restore);
        scope.Register(RenderBudgetPatches.RestoreShadows);
        scope.Register(IndoorBudgetLease.Restore);
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        scope.Register(static () => SceneManager.sceneUnloaded -= OnSceneUnloaded);
    }

    private static void OnSceneUnloaded(Scene _)
    {
        IndoorBudgetLease.Restore();
        RenderBudgetPatches.RestoreShadows();
        NightSkyPatch.Restore();
    }
}
