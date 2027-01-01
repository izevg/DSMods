using System;
using System.Reflection;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using Hshop.UI;
using Hshop.UI.Depth;
using Hshop.UI.ViewModels;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

public sealed class ProtonPerfModule : IModModule
{
    private static PatchAdmission? s_admission;

    internal static PatchAdmission? Admission => s_admission;

    internal static bool CanPatch => s_admission?.IsOpen != false;

    public string Id => "ProtonPerf";

    public string Description =>
        "Retire owned rendering assets and smooth shelf, card art, and UI work.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config)
    {
        StockRebuildPatch.QuietSeconds = config.Bind(
            Id,
            "ShelfQuietSeconds",
            0.30f,
            new ConfigDescription(
                "Delay a stale shelf rebuild until changes stop. Zero disables the delay.",
                new AcceptableValueRange<float>(0f, (float)ShelfRebuildWindow.MaxWaitSeconds)
            )
        );
        CardArtPatch.ConfiguredIdleSeconds = config.Bind(
            Id,
            "CardArtIdleSeconds",
            CardArtTrimBudget.DefaultIdleSeconds,
            new ConfigDescription(
                "Idle time before trimming card art on systems reporting at least 28 GiB of usable RAM.",
                new AcceptableValueRange<float>(CardArtTrimBudget.OriginalIdleSeconds, 60f)
            )
        );
    }

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => s_admission = admission);
        DeclareLifecycle(plan);
        DeclarePerformance(plan);
        return plan;
    }

    public void Activate(TeardownScope scope)
    {
        scope.Register(StockRebuildPatch.ReleaseStates);
        scope.Register(UiLifecyclePatches.ReleaseAllRoots);
    }

    private static void DeclareLifecycle(PatchPlan installer)
    {
        installer.Transpile(ResourcePatches.PileEmitter(), ResourcePatches.PileMeshes);
        installer.Postfix(
            AccessTools.DeclaredMethod(typeof(TcgPackOpening), nameof(TcgPackOpening.MakeGrade)),
            ResourcePatches.GradeCreated
        );
        installer.Prefix(
            AccessTools.DeclaredMethod(
                typeof(TcgBinder),
                nameof(TcgBinder.Show),
                [typeof(TcgGame), typeof(string)]
            ),
            EventPatches.BeforeBinderShow
        );
        installer.Postfix(
            AccessTools.DeclaredMethod(typeof(TcgBinder), nameof(TcgBinder.Hide)),
            CardArtPatch.AfterBinderHide
        );
        CardArtPatch.DeclareInit(installer);
        installer.Prefix(
            AccessTools.DeclaredMethod(typeof(TcgGame), nameof(TcgGame.OnDestroy)),
            CardArtPatch.BeforeTcgGameDestroy
        );
        installer.Transpile(
            AccessTools.DeclaredConstructor(
                typeof(HsScreen),
                [typeof(HsUIRoot), typeof(UiScreen), typeof(string)]
            ),
            UiLifecyclePatches.TrackScreenSubscription
        );
        installer.Prefix(
            AccessTools.DeclaredMethod(typeof(HsUIRoot), nameof(HsUIRoot.OnDisable)),
            EventPatches.BeforeUiTeardown
        );
        installer.Prefix(
            AccessTools.DeclaredMethod(typeof(HsUIRoot), nameof(HsUIRoot.Build)),
            EventPatches.BeforeUiTeardown
        );
        MethodInfo depthInstall = AccessTools.DeclaredMethod(
            typeof(DepthUi),
            nameof(DepthUi.Install)
        );
        installer.Prefix(
            depthInstall,
            (UiLifecyclePatches.DepthInstallPrefix)UiLifecyclePatches.BeforeDepthUiInstall
        );
        installer.Postfix(depthInstall, UiLifecyclePatches.AfterDepthUiInstall);
        installer.Transpile(
            AccessTools.DeclaredMethod(typeof(HsUiScale), nameof(HsUiScale.FitScreen)),
            EventPatches.FitScreen
        );
    }

    private static void DeclarePerformance(PatchPlan installer)
    {
        RegisterHotPathPatch.Install(installer);
        installer.Postfix(
            AccessTools.DeclaredConstructor(typeof(StockBatcher.Batch), Type.EmptyTypes),
            StockRebuildPatch.BatchCreated
        );
        installer.Postfix(
            AccessTools.DeclaredMethod(
                typeof(StockBatcher.Batch),
                nameof(StockBatcher.Batch.Collect)
            ),
            StockRebuildPatch.BatchCollected
        );
        installer.Postfix(
            AccessTools.DeclaredMethod(
                typeof(StockBatcher.Batch),
                nameof(StockBatcher.Batch.Settle)
            ),
            StockRebuildPatch.BatchSettled
        );
        StockRebuildPatch.DeclareTick(installer);
        StaffPlacementPatch.Declare(installer);
        installer.Prefix(
            AccessTools.DeclaredMethod(typeof(StockBatcher), nameof(StockBatcher.Afford)),
            (StockRebuildPatch.AffordPrefix)StockRebuildPatch.Afford
        );
        MethodInfo freeCardArt = AccessTools.DeclaredMethod(
            typeof(TcgGame),
            nameof(TcgGame.FreeCardArt)
        );
        installer.Prefix(freeCardArt, CardArtPatch.BeforeFreeCardArt);
        installer.Transpile(freeCardArt, CardArtPatch.FreeCardArt);
        installer.Transpile(
            AccessTools.DeclaredMethod(typeof(TcgLibrary), nameof(TcgLibrary.Trim)),
            CardArtPatch.Trim
        );
        installer.Transpile(
            AccessTools.DeclaredMethod(typeof(GameInteract), nameof(GameInteract.Hook)),
            InteractorPatch.Hook
        );
        installer.Transpile(
            AccessTools.DeclaredMethod(typeof(DepthPcScreen), nameof(DepthPcScreen.Refresh)),
            FurnitureSignaturePatch.Refresh
        );
        MethodInfo nextRestock = RestockBuffersPatch.Target();
        installer.Prefix(nextRestock, RestockBuffersPatch.Acquire);
        installer.Transpile(nextRestock, RestockBuffersPatch.NextRestock);
        installer.Finalizer(nextRestock, RestockBuffersPatch.Release);
    }
}
