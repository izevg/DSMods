using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game.Cleaning;
using UnityEngine;
using UnityEngine.AI;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotVacRoutes
{
    internal static bool GoHome(RobotVac __instance)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        RobotRuntime state = RobotVacState.GetOrCreateState(__instance);
        if (
            RobotVacLifetime.IsInsideTick(__instance)
            && state.DeferredPickJustOccurredInTick
            && state.DeferringForFloorBuild
            && __instance.mode == RobotVac.Mode.Cleaning
            && __instance.runTime <= RobotVac.MaxRun
            && RobotWorld.Current.IsDockActive(__instance)
        )
        {
            state.DeferredPickJustOccurredInTick = false;
            __instance.corners.Clear();
            __instance.corner = 0;
            return false;
        }

        state.DeferredPickJustOccurredInTick = false;
        state.DeferringForFloorBuild = false;
        state.ManualStartPending = false;
        state.TargetBlockId = -1;
        if (
            __instance.mode
            is not (RobotVac.Mode.Docked or RobotVac.Mode.Returning or RobotVac.Mode.Docking)
        )
        {
            state.Progress.ResetReturnEpisode();
            RobotReturn.Repath(__instance, state);
        }

        return false;
    }

    internal static bool Drive(RobotVac __instance, float dt, bool reverse, ref bool __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        if (__instance.Scripted && __instance.mode == RobotVac.Mode.Cleaning)
        {
            return true;
        }

        __result =
            RobotVacState.TryGetState(__instance, out RobotRuntime state)
            && RobotDrive.Advance(__instance, state, dt, reverse);
        return false;
    }

    internal static bool Blocked(ref bool __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        __result = false;
        return false;
    }

    internal static bool GiveWay(ref bool __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        __result = false;
        return false;
    }

    internal static bool PickTarget(RobotVac __instance, float min, ref bool __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        RobotRuntime state = RobotVacState.GetOrCreateState(__instance);
        __result = RobotFloorMap.TryPickNearestDirt(__instance, state, min);
        return false;
    }

    internal static bool PathTo(RobotVac __instance, Vector3 to, ref bool __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        RobotRuntime state = RobotVacState.GetOrCreateState(__instance);
        state.TargetBlockId = -1;
        __result = RobotFloorMap.TryPlanPath(
            __instance,
            state,
            RobotWorld.Current.GetPosition(__instance),
            to
        );
        return false;
    }

    internal static bool FloorAt(RobotVac __instance, Vector3 p, float fallback, ref float __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return true;
        }

        __result = RobotClearance.TryFloorHeight(__instance, p, out float surfaceY)
            ? surfaceY
            : fallback;
        return false;
    }
}
