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

internal static class RobotVacLifetime
{
    [ThreadStatic]
    private static RobotVac? s_tickingRobot;

    [ThreadStatic]
    private static RobotVac? s_togglingRobot;

    internal static bool IsInsideTick(RobotVac robot) => ReferenceEquals(s_tickingRobot, robot);

    internal static bool IsInsideManualToggle(RobotVac robot) =>
        ReferenceEquals(s_togglingRobot, robot);

    internal static void Built(RobotVac __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return;
        }

        var state = new RobotRuntime(__result.GetComponent<BoxCollider>());
        RobotVacState.RegisterBuilt(__result, state);
        KeepPassable(__result);
    }

    internal static void KeepPassable(RobotVac __instance)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return;
        }

        s_tickingRobot = __instance;
        if (__instance.obstacle != null)
        {
            DisableObstacle(__instance.obstacle, false);
        }

        if (!RobotVacState.TryGetState(__instance, out RobotRuntime state))
        {
            return;
        }

        state.DeferredPickJustOccurred = false;
        if (state.Collider != null && !state.Collider.isTrigger)
        {
            state.Collider.isTrigger = true;
        }

        ResumeNavigation(__instance, state);
    }

    internal static void ResumeNavigation(RobotVac robot, RobotRuntime state)
    {
        if (!RobotFloorMap.StepPendingBuild(robot))
        {
            return;
        }

        if (robot.mode == RobotVac.Mode.Returning && robot.dock != null)
        {
            RobotReturn.TryRetry(robot, state);
            return;
        }

        state.ReturnPath.Clear();
        if (
            robot.mode != RobotVac.Mode.Docked
            && (robot.mode != RobotVac.Mode.Cleaning || robot.Scripted)
        )
        {
            state.CancelRoute();
            return;
        }

        if (state.DeferringForFloorBuild || state.DeferringForDirtRoute)
        {
            state.DeferringForFloorBuild = false;
            HandleCompletedFloorBuild(robot, state);
            return;
        }

        if (state.DetourPending && robot.mode == RobotVac.Mode.Cleaning)
        {
            Vector3 position = RobotWorld.Current.GetPosition(robot);
            RobotFloorMap.TryRerouteCleaningDetour(
                robot,
                state,
                position,
                position,
                allowTransientMark: false
            );
            if (state.TargetBlockId >= 0 || state.DetourPending)
            {
                return;
            }
        }
        else if (!state.HasPendingRoute && !state.DetourPending)
        {
            return;
        }

        // A lost pick continuation or a mopped detour must reselect before driving.
        state.DeferredPickMinDirt = state.CurrentMinDirt;
        HandleCompletedFloorBuild(robot, state);
    }

    internal static void TickFinalizer(RobotVac __instance)
    {
        if (ReferenceEquals(s_tickingRobot, __instance))
        {
            s_tickingRobot = null;
        }

        if (RobotVacState.TryGetState(__instance, out RobotRuntime state))
        {
            state.DeferredPickJustOccurred = false;
        }
    }

    internal static void TogglePrefix(RobotVac __instance)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return;
        }

        s_togglingRobot = __instance;
        RobotRuntime state = RobotVacState.GetOrCreateState(__instance);
        state.ManualStartQueuedThisToggle = false;
    }

    internal static void TogglePostfix(RobotVac __instance, ref string? __result)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return;
        }

        if (
            RobotVacState.TryGetState(__instance, out RobotRuntime state)
            && state.ManualStartQueuedThisToggle
        )
        {
            __result = null;
        }
    }

    internal static void ToggleFinalizer(RobotVac __instance)
    {
        if (ReferenceEquals(s_togglingRobot, __instance))
        {
            s_togglingRobot = null;
        }

        if (RobotVacState.TryGetState(__instance, out RobotRuntime state))
        {
            state.ManualStartQueuedThisToggle = false;
            state.DeferredPickJustOccurred = false;
        }
    }

    private static void HandleCompletedFloorBuild(RobotVac robot, RobotRuntime state)
    {
        if (robot.mode == RobotVac.Mode.Docked)
        {
            bool canStart =
                RobotWorld.Current.IsDockActive(robot)
                && (
                    state.ManualStartPending
                    || (
                        state.DeferringForDirtRoute
                        && robot.charge >= 20f
                        && (robot.sys?.Grid(robot.Level)?.MaxBlock ?? 0f) >= 0.18f
                    )
                );
            if (
                canStart
                && RobotFloorMap.TryPickNearestDirt(robot, state, state.DeferredPickMinDirt)
            )
            {
                state.ManualStartPending = false;
                StartLeavingFromDock(robot);
            }
            else if (!canStart || (!state.DeferringForFloorBuild && !state.DeferringForDirtRoute))
            {
                state.ManualStartPending = false;
                state.CancelRoute();
            }

            return;
        }

        if (
            robot.runTime > RobotVac.MaxRun
            || !RobotWorld.Current.IsDockActive(robot)
            || (
                !RobotFloorMap.TryPickNearestDirt(robot, state, state.DeferredPickMinDirt)
                && !state.DeferringForFloorBuild
                && !state.DeferringForDirtRoute
            )
        )
        {
            RobotVacRoutes.GoHome(robot);
        }
    }

    private static void StartLeavingFromDock(RobotVac robot)
    {
        robot.charge = 20f;
        RobotWorld.Current.Unpark(robot);
        robot.mode = RobotVac.Mode.Leaving;
        robot.runTime = 0f;
        robot.corners.Clear();
        robot.corners.Add(RobotWorld.Current.GetExitPoint(robot));
        robot.corner = 0;
    }

    private static void DisableObstacle(NavMeshObstacle obstacle, bool incomingEnabled)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            obstacle.enabled = incomingEnabled;
            return;
        }

        if (obstacle.enabled)
        {
            obstacle.enabled = false;
        }

        if (obstacle.carving)
        {
            obstacle.carving = false;
        }
    }

    internal static List<CodeInstruction> DisableObstacleWrites(
        IEnumerable<CodeInstruction> instructions,
        MethodBase original
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            NpcRobotAiModule.Admission,
            original,
            RewriteObstacleWrite
        );

    private static List<CodeInstruction> RewriteObstacleWrite(List<CodeInstruction> body)
    {
        MethodInfo setter = AccessTools.PropertySetter(
            typeof(Behaviour),
            nameof(Behaviour.enabled)
        );
        FieldInfo giveWay = AccessTools.DeclaredField(typeof(RobotVac), nameof(RobotVac.GiveWay));
        FieldInfo obstacle = AccessTools.DeclaredField(typeof(RobotVac), nameof(RobotVac.obstacle));
        int index = PatchInstructions.RequireSingle(
            body,
            (position, code) =>
                position >= 4
                && code.Calls(setter)
                && (body[position - 4].LoadsLocal() || body[position - 4].LoadsField(obstacle))
                && body[position - 3].LoadsField(giveWay)
                && body[position - 2].LoadsConstant(0)
                && body[position - 1].opcode == OpCodes.Ceq,
            "RobotVac obstacle enable write"
        );
        body[index].ReplaceWithCall(DisableObstacle);
        return body;
    }

    internal static List<CodeInstruction> UseCleaningThreshold(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            NpcRobotAiModule.Admission,
            nameof(UseCleaningThreshold),
            RewriteThreshold
        );

    private static List<CodeInstruction> RewriteThreshold(List<CodeInstruction> body)
    {
        MethodInfo pick = AccessTools.DeclaredMethod(
            typeof(RobotVac),
            nameof(RobotVac.PickTarget),
            [typeof(float)]
        );
        int index = PatchInstructions.RequireSingle(
            body,
            (position, code) =>
                position + 1 < body.Count
                && code.LoadsConstant(0.02f)
                && body[position + 1].Calls(pick),
            "RobotVac manual start threshold"
        );
        body[index].ReplaceWithCall(ManualStartThreshold);
        return body;
    }

    internal static float ManualStartThreshold() => NpcRobotAiModule.CanPatch ? 0.08f : 0.02f;

    internal static void Parked(RobotVac __instance)
    {
        if (!NpcRobotAiModule.CanPatch)
        {
            return;
        }

        if (RobotVacState.TryGetState(__instance, out RobotRuntime state))
        {
            state.ResetOnPark(__instance.skip);
        }
    }
}
