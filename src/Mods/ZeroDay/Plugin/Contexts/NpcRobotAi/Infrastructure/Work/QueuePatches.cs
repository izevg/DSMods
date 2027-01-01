using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class QueuePatches
{
    internal static void Declare(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(CustomerAgent), nameof(CustomerAgent.Watchdog)),
            prefix: new HarmonyMethod(typeof(QueuePatches), nameof(WatchdogBefore)),
            postfix: new HarmonyMethod(typeof(QueuePatches), nameof(WatchdogAfter))
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(CustomerAgent), nameof(CustomerAgent.Arrived)),
            postfix: new HarmonyMethod(typeof(QueuePatches), nameof(Arrived))
        );
    }

    private static void WatchdogBefore(CustomerAgent __instance, out bool __state) =>
        __state = __instance.state == CustomerAgent.State.ToQueue && __instance.unstick == 2;

    private static void WatchdogAfter(CustomerAgent __instance, bool __state)
    {
        if (__state && __instance.state == CustomerAgent.State.ToQueue && __instance.unstick == 3)
        {
            __instance.unstick = 0;
            __instance.noProgress = 0f;
            __instance.progressPos = __instance.transform.position;
        }
    }

    private static void Arrived(CustomerAgent __instance, float tol, ref bool __result)
    {
        if (__result && __instance.state == CustomerAgent.State.ToQueue && __instance.spot != null)
        {
            Vector3 delta = __instance.spot.transform.position - __instance.transform.position;
            __result = Arrival.AtQueuePoint(
                new System.Numerics.Vector3(delta.x, delta.y, delta.z),
                tol
            );
        }
    }
}
