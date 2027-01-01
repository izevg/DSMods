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

internal static class RobotVacPatches
{
    internal static void Declare(PatchPlan plan)
    {
        DeclareLifetime(plan);
        DeclareRoutes(plan);
    }

    private static void DeclareLifetime(PatchPlan plan)
    {
        Patch(
            plan,
            nameof(RobotVac.Build),
            typeof(RobotVacLifetime),
            postfix: nameof(RobotVacLifetime.Built),
            transpiler: nameof(RobotVacLifetime.DisableObstacleWrites)
        );
        Patch(
            plan,
            nameof(RobotVac.Tick),
            typeof(RobotVacLifetime),
            prefix: nameof(RobotVacLifetime.KeepPassable),
            transpiler: nameof(RobotVacLifetime.DisableObstacleWrites),
            finalizer: nameof(RobotVacLifetime.TickFinalizer)
        );
        Patch(
            plan,
            nameof(RobotVac.Toggle),
            typeof(RobotVacLifetime),
            prefix: nameof(RobotVacLifetime.TogglePrefix),
            postfix: nameof(RobotVacLifetime.TogglePostfix),
            transpiler: nameof(RobotVacLifetime.UseCleaningThreshold),
            finalizer: nameof(RobotVacLifetime.ToggleFinalizer)
        );
        Patch(
            plan,
            nameof(RobotVac.Park),
            typeof(RobotVacLifetime),
            postfix: nameof(RobotVacLifetime.Parked)
        );
    }

    private static void DeclareRoutes(PatchPlan plan)
    {
        Patch(
            plan,
            nameof(RobotVac.GoHome),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.GoHome)
        );
        Patch(
            plan,
            nameof(RobotVac.Drive),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.Drive)
        );
        Patch(
            plan,
            nameof(RobotVac.Blocked),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.Blocked)
        );
        Patch(
            plan,
            nameof(RobotVac.GiveWayTo),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.GiveWay)
        );
        Patch(
            plan,
            nameof(RobotVac.PickTarget),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.PickTarget)
        );
        Patch(
            plan,
            nameof(RobotVac.PathTo),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.PathTo)
        );
        Patch(
            plan,
            nameof(RobotVac.FloorAt),
            typeof(RobotVacRoutes),
            prefix: nameof(RobotVacRoutes.FloorAt)
        );
    }

    private static void Patch(
        PatchPlan plan,
        string method,
        Type callbacks,
        string? prefix = null,
        string? postfix = null,
        string? transpiler = null,
        string? finalizer = null
    ) =>
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(RobotVac), method),
            prefix: prefix is null ? null : new HarmonyMethod(callbacks, prefix),
            postfix: postfix is null ? null : new HarmonyMethod(callbacks, postfix),
            transpiler: transpiler is null ? null : new HarmonyMethod(callbacks, transpiler),
            finalizer: finalizer is null ? null : new HarmonyMethod(callbacks, finalizer)
        );
}
