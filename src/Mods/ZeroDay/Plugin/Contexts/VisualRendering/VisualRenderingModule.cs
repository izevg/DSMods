using BepInEx.Configuration;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Game;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

public sealed class VisualRenderingModule : IModModule, ISdkModule
{
    internal static PatchAdmission? Admission { get; private set; }
    internal static ConfigEntry<bool>? SmoothShadows { get; set; }
    internal static ConfigEntry<bool>? DarkenSky { get; set; }
    internal static ConfigEntry<bool>? IndoorBudget { get; set; }

    internal static ConfigEntry<bool>? PortalCulling { get; private set; }
    internal static ConfigEntry<bool>? BehindCameraSmallShadowCulling { get; private set; }
    internal static ConfigEntry<bool>? FigureShadowProxy { get; private set; }
    internal static ConfigEntry<bool>? FigureVisualLod1 { get; private set; }

    internal static ConfigEntry<string>? CustomItemsStaticFigures { get; private set; }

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
                "Use conservative distance hysteresis for stock, props and shelf figures."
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
        BindCulling(config);
    }

    private void BindCulling(IModConfig config)
    {
        PortalCulling = config.Bind(
            Id,
            "PortalCulling",
            true,
            new ConfigDescription("Cull confirmed exterior groups behind shop walls.")
        );
        BehindCameraSmallShadowCulling = config.Bind(
            Id,
            "BehindCameraSmallShadowCulling",
            true,
            new ConfigDescription("Cull small offscreen casters whose shadows miss the view.")
        );
        CustomItemsStaticFigures = config.Bind(
            Id,
            "CustomItemsStaticFigures",
            "",
            new ConfigDescription(
                "Comma-separated product IDs for immutable, opaque figures from the locked CustomItems 1.14.1 or 1.15.0 provider."
            )
        );
        FigureShadowProxy = config.Bind(
            Id,
            "FigureShadowProxy",
            false,
            new ConfigDescription(
                "Use experimental reduced shadow geometry on eligible shelf figures."
            )
        );
        FigureVisualLod1 = config.Bind(
            Id,
            "FigureVisualLod1",
            false,
            new ConfigDescription(
                "Use experimental reduced visual geometry on eligible shelf figures."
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
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Lights)),
            LocalLightBudget.Transpile
        );
        plan.Postfix(
            AccessTools.DeclaredMethod(typeof(ShopGame), "FloorsFrom"),
            WorldRenderScope.AddFloors
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(HsTimeOfDay), nameof(HsTimeOfDay.Apply)),
            prefix: new HarmonyMethod(typeof(WorldRenderScope), nameof(WorldRenderScope.Restore))
            {
                priority = Priority.First,
            }
        );
        plan.Postfix(
            AccessTools.DeclaredMethod(typeof(HsTimeOfDay), nameof(HsTimeOfDay.Apply)),
            NightSkyPatch.AfterApply
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(HsQuality), nameof(HsQuality.Apply)),
            prefix: new HarmonyMethod(typeof(WorldRenderScope), nameof(WorldRenderScope.Restore))
            {
                priority = Priority.First,
            }
        );
        FigureRestorationPatches.Add(plan);
        return plan;
    }

    public void Connect(IModContext context)
    {
        ShadowBudgetAdapter.Connect(context);
        FigureProviderCheck.Connect(context);
        FigureRuntime.Connect(context);
    }

    public void Activate(TeardownScope scope)
    {
        scope.Register(NightSkyPatch.Restore);
        scope.Register(RenderBudgetPatches.RestoreShadows);
        scope.Register(IndoorBudgetLease.Restore);
        RenderPipelineManager.beginContextRendering += WorldRenderScope.BeginContext;
        RenderPipelineManager.endContextRendering += WorldRenderScope.EndContext;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += WorldRenderScope.EndCamera;
        scope.Register(static () =>
        {
            RenderPipelineManager.beginContextRendering -= WorldRenderScope.BeginContext;
            RenderPipelineManager.endContextRendering -= WorldRenderScope.EndContext;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= WorldRenderScope.EndCamera;
            WorldRenderScope.Reset();
            FigureRuntime.Reset();
            LocalLightBudget.Reset();
        });
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        scope.Register(static () => SceneManager.sceneUnloaded -= OnSceneUnloaded);
    }

    private static void OnBeginCamera(ScriptableRenderContext _, Camera camera) =>
        WorldRenderScope.BeginCamera(
            camera,
            PortalCulling?.Value == true,
            BehindCameraSmallShadowCulling?.Value == true,
            FigureShadowProxy?.Value == true,
            FigureVisualLod1?.Value == true,
            CustomItemsStaticFigures?.Value ?? ""
        );

    private static void OnSceneUnloaded(Scene _)
    {
        WorldRenderScope.Reset();
        FigureRuntime.Reset();
        LocalLightBudget.Reset();
        IndoorBudgetLease.Restore();
        RenderBudgetPatches.RestoreShadows();
        NightSkyPatch.Restore();
    }
}
