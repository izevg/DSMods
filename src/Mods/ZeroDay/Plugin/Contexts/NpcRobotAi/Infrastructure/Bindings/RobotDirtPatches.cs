using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop.Game.Cleaning;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotDirtPatches
{
    internal static void Declare(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(DirtGrid), nameof(DirtGrid.ClearChanged)),
            prefix: new HarmonyMethod(typeof(RobotDirtPatches), nameof(BeforeClearChanged))
            {
                priority = Priority.Last,
            }
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(DirtGrid), nameof(DirtGrid.Decode)),
            postfix: new HarmonyMethod(typeof(RobotDirtPatches), nameof(AfterDecode))
        );
    }

    private static void BeforeClearChanged(DirtGrid __instance, bool __runOriginal)
    {
        if (__runOriginal && NpcRobotAiModule.CanPatch)
        {
            RobotDirtSource.PreserveDirtyRect(__instance);
        }
    }

    private static void AfterDecode(DirtGrid __instance, bool __runOriginal)
    {
        if (__runOriginal && NpcRobotAiModule.CanPatch)
        {
            RobotDirtSource.Invalidate(__instance);
        }
    }
}
