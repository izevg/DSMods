using System;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotObstaclePatches
{
    internal static void Declare(PatchPlan plan)
    {
        Patch(plan, typeof(FixtureRegistry), nameof(FixtureRegistry.Register));
        Patch(plan, typeof(FixtureRegistry), nameof(FixtureRegistry.Spawn));
        Patch(plan, typeof(DepthGame), "ApplyLayout");
        Patch(plan, typeof(DepthGame), "AfterLayoutChange");
        Patch(plan, typeof(DepthGame), "OnStageChanged");
        Patch(plan, typeof(DepthGame), nameof(DepthGame.MoveFixture));
        Patch(plan, typeof(Door), "OnEnable");
        Patch(plan, typeof(Door), "OnDisable");
        Patch(plan, typeof(Door), nameof(Door.Toggle), nameof(AfterDoorChange));
        Patch(plan, typeof(Door), nameof(Door.Snap), nameof(AfterDoorChange));
        Patch(plan, typeof(StorageRack), "OnEnable");
        Patch(plan, typeof(StorageRack), "OnDisable");
        Patch(plan, typeof(StorageRack), nameof(StorageRack.Store));
        Patch(plan, typeof(StockBox), "OnEnable");
        Patch(plan, typeof(StockBox), "OnDisable");
        Patch(plan, typeof(StockBox), nameof(StockBox.RefreshVisual), nameof(AfterBoxVisual));
        Patch(plan, typeof(Carryable), nameof(Carryable.Pickup), nameof(AfterCarryableChange));
        Patch(plan, typeof(Carryable), nameof(Carryable.Drop), nameof(AfterCarryableChange));
        Patch(plan, typeof(Carryable), nameof(Carryable.PutDown), nameof(AfterCarryableChange));
        Patch(plan, typeof(Carryable), nameof(Carryable.PlaceAt), nameof(AfterCarryableChange));
    }

    private static void Patch(
        PatchPlan plan,
        Type owner,
        string method,
        string callback = nameof(AfterChange)
    ) =>
        plan.Patch(
            AccessTools.DeclaredMethod(owner, method),
            postfix: new HarmonyMethod(typeof(RobotObstaclePatches), callback)
        );

    private static void AfterChange(bool __runOriginal)
    {
        if (__runOriginal && NpcRobotAiModule.CanPatch)
        {
            RobotFloorMap.MarkObstacleDirty();
            ObstacleEvents.NotifyDirty(recollect: false);
        }
    }

    internal static void AfterDoorChange(Door __instance, bool __runOriginal)
    {
        if (__runOriginal && NpcRobotAiModule.CanPatch && __instance != null)
        {
            RobotFloorMap.MarkObstacleDirty(__instance, recollect: false);
            ObstacleEvents.NotifyDirty(recollect: false);
        }
    }

    internal static void AfterCarryableChange(Carryable __instance, bool __runOriginal)
    {
        if (!__runOriginal || !NpcRobotAiModule.CanPatch || __instance == null)
        {
            return;
        }

        StockBox? box = __instance.GetComponent<StockBox>();
        if (box != null)
        {
            RobotFloorMap.MarkObstacleDirty(box, recollect: false);
            ObstacleEvents.NotifyDirty(recollect: false);
        }
    }

    private static void AfterBoxVisual(StockBox __instance, bool __runOriginal)
    {
        if (__runOriginal && NpcRobotAiModule.CanPatch)
        {
            RobotFloorMap.MarkObstacleDirty(__instance, recollect: true);
            ObstacleEvents.NotifyDirty(recollect: true);
        }
    }
}
