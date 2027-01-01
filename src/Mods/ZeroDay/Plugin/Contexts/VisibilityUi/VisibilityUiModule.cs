using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Gacha;
using Hshop.Tcg;
using Hshop.UI;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

public sealed class VisibilityUiModule : IModModule
{
    internal static PatchAdmission? Admission { get; private set; }

    internal static bool CanPatch => Admission?.IsOpen != false;

    public string Id => "VisibilityUi";

    public string Description =>
        "Fix counter visibility, wipe-close cleanup, gamepad input, and economy and load state.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config) { }

    public void Activate(TeardownScope scope) => scope.Register(PromoDisplayPatches.Deactivate);

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => Admission = admission);
        DeclareUi(plan);
        DeclareSession(plan);
        return plan;
    }

    private static void DeclareUi(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(SlotPlacer), nameof(SlotPlacer.Detach)),
            prefix: new HarmonyMethod(
                typeof(ScreenPatches.Detach),
                nameof(ScreenPatches.Detach.Before)
            ),
            finalizer: new HarmonyMethod(
                typeof(ScreenPatches.Detach),
                nameof(ScreenPatches.Detach.After)
            )
        );
        plan.Prefix(Target<HsScreen>(nameof(HsScreen.HideNow)), WipeAndInputPatches.HideNow.Before);
        plan.Prefix(
            Target<DialogueScreen>(nameof(DialogueScreen.OnOpen)),
            ScreenPatches.DialogueOpen.Before
        );
        plan.Prefix(
            Target<HsPadNav>(nameof(HsPadNav.Update)),
            WipeAndInputPatches.PadUpdate.Before
        );
        plan.Prefix(
            Target<HsPadNav>(nameof(HsPadNav.OnDisable)),
            WipeAndInputPatches.PadDisable.Before
        );
    }

    private static void DeclareSession(PatchPlan plan)
    {
        plan.Patch(
            Target<GachaSystem>(nameof(GachaSystem.CrowdTurn)),
            prefix: new HarmonyMethod(typeof(CrowdTurnPatches), nameof(CrowdTurnPatches.Before))
        );
        plan.Postfix(Target<CleanSystem>(nameof(CleanSystem.Refuse)), MopOrderPatches.Refuse.After);
        plan.Patch(
            Target<CleanSystem>(nameof(CleanSystem.DeliverMops)),
            prefix: new HarmonyMethod(
                typeof(MopOrderPatches.DeliverMops),
                nameof(MopOrderPatches.DeliverMops.Before)
            ),
            transpiler: new HarmonyMethod(
                typeof(MopOrderPatches.DeliverMops),
                nameof(MopOrderPatches.DeliverMops.KeepExtraOrders)
            )
        );
        plan.Prefix(
            AccessTools.DeclaredMethod(
                typeof(ShopGame),
                nameof(ShopGame.InitSteps),
                [typeof(GameConfig), typeof(GameState), typeof(SaveData)]
            ),
            LoadPatches.Init.Before
        );
        plan.Postfix(Target<ShopGame>(nameof(ShopGame.OnDestroy)), LoadPatches.Destroy.After);
        foreach (MethodBase target in LoadPatches.Detect.Targets())
        {
            plan.Transpile(target, LoadPatches.Detect.ReplaceLogCheck);
        }
        DeclareOpening(plan);
        DeclareEconomy(plan);
    }

    private static void DeclareOpening(PatchPlan plan)
    {
        plan.Patch(
            Target<TcgGame>(nameof(TcgGame.StartOpening)),
            prefix: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.BeforeStart)
            )
            {
                priority = int.MaxValue,
            },
            transpiler: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.WrapAddPulls)
            ),
            finalizer: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.AfterStart)
            )
        );
        plan.Patch(
            Target<TcgGame>(nameof(TcgGame.OpenHeldPack)),
            prefix: new HarmonyMethod(typeof(HeldPackPatches), nameof(HeldPackPatches.Before)),
            transpiler: new HarmonyMethod(
                typeof(HeldPackPatches),
                nameof(HeldPackPatches.WrapDebit)
            )
        );
        plan.Patch(
            Target<TcgGame>(nameof(TcgGame.OpenPromo)),
            prefix: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.Before)
            ),
            transpiler: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.WrapDebit)
            )
        );
        plan.Patch(
            Target<TcgPackOpening>(nameof(TcgPackOpening.Build)),
            prefix: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.BeforeBuild)
            ),
            postfix: new HarmonyMethod(
                typeof(PromoCreditPatches),
                nameof(PromoCreditPatches.AfterBuild)
            )
        );
    }

    private static void DeclareEconomy(PatchPlan plan)
    {
        plan.Patch(
            Target<TcgGame>(nameof(TcgGame.OnGameInit)),
            prefix: new HarmonyMethod(
                typeof(PromoDisplayPatches),
                nameof(PromoDisplayPatches.BeforeInit)
            ),
            postfix: new HarmonyMethod(
                typeof(PromoDisplayPatches),
                nameof(PromoDisplayPatches.AfterInit)
            )
            {
                priority = Priority.Last,
            },
            transpiler: new HarmonyMethod(
                typeof(PromoDisplayPatches),
                nameof(PromoDisplayPatches.TrackInit)
            ),
            finalizer: new HarmonyMethod(
                typeof(PromoDisplayPatches),
                nameof(PromoDisplayPatches.EndInit)
            )
        );
        plan.Postfix(Target<TcgGame>(nameof(TcgGame.OnDestroy)), PromoDisplayPatches.AfterDestroy);
        plan.Postfix(Target<Catalogue>(nameof(Catalogue.Add)), PromoDisplayPatches.AfterAdd);
        plan.Transpile(Target<TcgGame>(nameof(TcgGame.OnSold)), PromoDisplayPatches.OnSold);
        plan.Transpile(
            Target<TcgGame>(nameof(TcgGame.OnDayStarted)),
            PromoDisplayPatches.OnDayStarted
        );
    }

    private static MethodInfo Target<T>(string name) => AccessTools.DeclaredMethod(typeof(T), name);
}
