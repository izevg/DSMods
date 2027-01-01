using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotDockPatches
{
    private static readonly ConditionalWeakTable<
        PlacementController,
        DockPreviewState
    > PreviewStates = new();

    internal static void Declare(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(CleanSystem), nameof(CleanSystem.Attach)),
            postfix: new HarmonyMethod(typeof(RobotDockPatches), nameof(AfterCleanAttach))
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(CleanSystem), "OnDestroy"),
            postfix: new HarmonyMethod(typeof(RobotDockPatches), nameof(AfterCleanDestroy))
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(CleanSystem), nameof(CleanSystem.PlaceRule)),
            postfix: new HarmonyMethod(typeof(RobotDockPatches), nameof(AfterPlaceRule))
            {
                priority = Priority.Last,
            }
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(DepthGame), nameof(DepthGame.MoveFixture)),
            prefix: new HarmonyMethod(typeof(RobotDockPatches), nameof(MoveFixture))
            {
                priority = Priority.Last,
            }
        );
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(RobotVac), nameof(RobotVac.Restore)),
            prefix: new HarmonyMethod(typeof(RobotDockPatches), nameof(Restore))
        );
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(PlacementController),
                nameof(PlacementController.SetPose)
            ),
            prefix: new HarmonyMethod(typeof(RobotDockPatches), nameof(BeforeSetPose))
        );
        plan.Patch(
            AccessTools.DeclaredMethod(
                typeof(PlacementController),
                nameof(PlacementController.Tick)
            ),
            postfix: new HarmonyMethod(typeof(RobotDockPatches), nameof(AfterPlacementTick))
        );
    }

    internal static void AfterCleanAttach(
        CleanSystem __instance,
        ShopGame game,
        DepthGame depth,
        bool __runOriginal
    )
    {
        if (
            __runOriginal
            && ReferenceEquals(CleanSystem.Instance, __instance)
            && ReferenceEquals(__instance.g, game)
            && ReferenceEquals(__instance.d, depth)
            && __instance.root != null
        )
        {
            RobotFloorMap.WarmAllFloors(__instance);
        }
    }

    internal static void AfterCleanDestroy(CleanSystem __instance) =>
        RobotFloorMap.EvictOwner(__instance);

    private static void AfterPlaceRule(
        CleanSystem __instance,
        FurnitureDef def,
        DepthFixture? moving,
        bool __runOriginal,
        ref PlacementResult? __result
    )
    {
        if (__runOriginal && __result is null)
        {
            PlaceRule(__instance, def, moving, ref __result);
        }
    }

    internal static bool PlaceRule(
        CleanSystem __instance,
        FurnitureDef def,
        DepthFixture? moving,
        ref PlacementResult? __result
    )
    {
        if (
            moving != null
            && IsNativeDock(moving)
            && ReferenceEquals(moving.def, def)
            && IsBusy(AssociatedRobot(moving, __instance))
        )
        {
            __result = PlacementResult.Fail(
                PlacementIssue.Overlap,
                RobotDockGuard.DockBusyEn,
                RobotDockGuard.DockBusyJa
            );
            return false;
        }

        return true;
    }

    internal static bool MoveFixture(
        DepthFixture? f,
        ref string? __result,
        bool __runOriginal = true
    )
    {
        if (
            __runOriginal
            && f != null
            && IsNativeDock(f)
            && IsBusy(AssociatedRobot(f, CleanSystem.Instance))
        )
        {
            __result = DepthGame.Pick(RobotDockGuard.DockBusyEn, RobotDockGuard.DockBusyJa);
            return false;
        }

        return true;
    }

    internal static bool Restore(RobotVac __instance, ref RobotSave? s)
    {
        if (
            s is null
            || __instance.dock == null
            || !IsNativeDock(__instance.dock)
            || !string.Equals(s.dock, __instance.dock.id, StringComparison.Ordinal)
            || !KnownMovingState(s.state)
            || RobotDockGuard.IsHomeState(s.state)
            || !Finite(s)
        )
        {
            return true;
        }

        if (
            RobotDockGuard.ShouldRecoverCrossFloorRestore(
                s.state,
                PlanSpace.Level(s.y),
                __instance.dock.Level
            )
        )
        {
            s = null;
            return true;
        }

        Vector3 savedPos = new(s.x, s.y, s.z);
        if (!RobotWorld.Current.IsValidSavedPose(__instance, savedPos))
        {
            if (!RobotWorld.Current.TryRecoverInvalidPose(__instance, savedPos, out savedPos))
            {
                s = null;
                return true;
            }

            s = CorrectedSave(s, savedPos);
        }

        if (RobotDockGuard.ShouldPreserveReturningRestore(s.state))
        {
            RobotWorld.Current.Unpark(__instance);
            RobotWorld.Current.SetPosition(__instance, savedPos);
            float halfRad = s.yaw * (Mathf.PI / 360f);
            RobotWorld.Current.SetRotation(
                __instance,
                new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad))
            );
            RobotReturn.Repath(__instance, RobotVacState.GetOrCreateState(__instance));
            return false;
        }

        return true;
    }

    private static RobotSave CorrectedSave(RobotSave source, Vector3 position) =>
        new()
        {
            dock = source.dock,
            state = source.state,
            yaw = source.yaw,
            x = position.x,
            y = position.y,
            z = position.z,
        };

    internal static void BeforeSetPose(PlacementController __instance)
    {
        if (!IsMovingRobotDock(__instance, out DepthFixture dock))
        {
            if (PreviewStates.TryGetValue(__instance, out DockPreviewState existing))
            {
                existing.Clear();
            }

            return;
        }

        bool busy = IsBusy(AssociatedRobot(dock, CleanSystem.Instance));
        DockPreviewState state = PreviewStates.GetOrCreateValue(__instance);
        if (state.HasChanged(dock, busy))
        {
            __instance.checkedKey = null;
        }

        state.Record(dock, busy);
    }

    internal static void AfterPlacementTick(PlacementController __instance)
    {
        if (!__instance.Active || !IsMovingRobotDock(__instance, out DepthFixture dock))
        {
            if (PreviewStates.TryGetValue(__instance, out DockPreviewState existing))
            {
                existing.Clear();
            }

            return;
        }

        if (!__instance.holdPose)
        {
            return;
        }

        bool busy = IsBusy(AssociatedRobot(dock, CleanSystem.Instance));
        DockPreviewState state = PreviewStates.GetOrCreateValue(__instance);
        if (state.HasChanged(dock, busy))
        {
            __instance.SetPose(__instance.pose);
        }
    }

    private static bool IsMovingRobotDock(PlacementController controller, out DepthFixture dock)
    {
        if (
            controller.moving != null
            && IsNativeDock(controller.moving)
            && ReferenceEquals(controller.def, controller.moving.def)
            && AssociatedRobot(controller.moving, CleanSystem.Instance) != null
        )
        {
            dock = controller.moving;
            return true;
        }

        dock = null!;
        return false;
    }

    private static bool IsNativeDock(DepthFixture dock) =>
        string.Equals(dock.def?.id, "robot_vacuum", StringComparison.Ordinal);

    private static bool KnownMovingState(string? state) =>
        string.IsNullOrEmpty(state)
        || state
            is nameof(RobotVac.Mode.Leaving)
                or nameof(RobotVac.Mode.Cleaning)
                or nameof(RobotVac.Mode.Returning)
                or nameof(RobotVac.Mode.Docking);

    private static bool Finite(RobotSave save) =>
        float.IsFinite(save.x)
        && float.IsFinite(save.y)
        && float.IsFinite(save.z)
        && float.IsFinite(save.yaw);

    private static bool IsBusy(RobotVac? robot) =>
        robot != null
        && robot.mode
            is RobotVac.Mode.Leaving
                or RobotVac.Mode.Cleaning
                or RobotVac.Mode.Returning
                or RobotVac.Mode.Docking;

    private static RobotVac? AssociatedRobot(DepthFixture dock, CleanSystem? clean)
    {
        if (clean != null && clean.robots is { } robots)
        {
            foreach (RobotVac robot in robots)
            {
                if (robot != null && ReferenceEquals(robot.dock, dock))
                {
                    return robot;
                }
            }
        }

        return null;
    }

    private sealed class DockPreviewState
    {
        private DepthFixture? _dock;
        private bool _busy;
        private bool _known;

        internal bool HasChanged(DepthFixture dock, bool busy) =>
            !_known || !ReferenceEquals(_dock, dock) || _busy != busy;

        internal void Record(DepthFixture dock, bool busy)
        {
            _dock = dock;
            _busy = busy;
            _known = true;
        }

        internal void Clear()
        {
            _dock = null;
            _busy = false;
            _known = false;
        }
    }
}
