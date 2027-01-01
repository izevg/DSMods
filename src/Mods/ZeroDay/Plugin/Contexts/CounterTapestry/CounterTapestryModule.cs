using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop;
using Hshop.Game;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

public sealed class CounterTapestryModule : IModModule
{
    private static PatchAdmission? s_admission;

    internal static PatchAdmission? Admission => s_admission;

    internal static bool CanPatch => s_admission?.IsOpen != false;

    public string Id => "CounterTapestry";

    public string Description =>
        "Roll up B2 tapestries at checkout and account for their pile height.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config)
    {
        // The plugin binds this module's enable switch under [Modules].
    }

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => s_admission = admission);
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Begin),
                [typeof(CustomerAgent), typeof(List<Product>)]
            ),
            prefix: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.BeforeBegin)
            ),
            transpiler: new HarmonyMethod(
                typeof(CounterTapestryThickness),
                nameof(CounterTapestryThickness.Begin)
            ),
            finalizer: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.AfterBegin)
            )
        );
        RegisterBagging(plan);
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)]
            ),
            prefix: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.BeforeClear)
            ),
            finalizer: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.AfterClear)
            )
        );
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.UntameOnCounter),
                [typeof(CounterItem)]
            ),
            postfix: new HarmonyMethod(typeof(CounterTapestryModule), nameof(AfterUntame))
        );
        return plan;
    }

    private static void RegisterBagging(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.ScanOne),
                [typeof(CounterItem), typeof(bool)]
            ),
            prefix: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.BeforeScan)
            ),
            transpiler: new HarmonyMethod(
                typeof(CounterTapestryThickness),
                nameof(CounterTapestryThickness.ScanOne)
            )
            {
                priority = Priority.First,
            },
            finalizer: new HarmonyMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.AfterScan)
            )
        );
    }

    public void Activate(TeardownScope scope) => CounterTapestryVisual.Activate(scope);

    private static void AfterUntame(CounterItem? ci, bool __runOriginal)
    {
        if (
            CanPatch
            && __runOriginal
            && ci != null
            && ci.register?.Session is { } session
            && ci.product != null
        )
        {
            CounterTapestryVisual.RestoreUnrolledVisual(ci.product, ci.register, session);
        }
    }
}
