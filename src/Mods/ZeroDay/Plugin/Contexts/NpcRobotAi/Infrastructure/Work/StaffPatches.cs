using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using UnityEngine.AI;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class StaffPatches
{
    private static readonly ConditionalWeakTable<StaffAgent, StaffRecovery> Recovery = new();

    internal static void Declare(PatchPlan plan)
    {
        Patch(plan, nameof(StaffAgent.Spawn), postfix: nameof(Spawned));
        Patch(plan, nameof(StaffAgent.Tick), prefix: nameof(LeavingTick));
        Patch(plan, nameof(StaffAgent.Unstick), prefix: nameof(Unstick));
        Patch(plan, nameof(StaffAgent.Restocker), prefix: nameof(Restocker));
        Patch(plan, nameof(StaffAgent.GiveWayAtDoor), prefix: nameof(GiveWayAtDoor));
        Patch(plan, nameof(StaffAgent.MakeRoomFor), prefix: nameof(MakeRoomFor));
        Patch(plan, nameof(StaffAgent.JobChanged), postfix: nameof(JobChanged));
    }

    private static void Patch(
        PatchPlan plan,
        string method,
        string? prefix = null,
        string? postfix = null
    ) =>
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(StaffAgent), method),
            prefix is null ? null : new HarmonyMethod(typeof(StaffPatches), prefix),
            postfix is null ? null : new HarmonyMethod(typeof(StaffPatches), postfix)
        );

    private static void Spawned(StaffAgent __result) => Recovery.Add(__result, new StaffRecovery());

    private static bool LeavingTick(StaffAgent __instance)
    {
        if (!__instance.Leaving)
        {
            return true;
        }

        StaffDoorYield.Release(__instance);
        __instance.asideAt = null;
        __instance.asideFrom = null;
        __instance.MindDoors();
        __instance.GoingHome(Time.deltaTime);
        return false;
    }

    private static bool Unstick(StaffAgent __instance, Vector3 target, float dt)
    {
        if (Recovery.TryGetValue(__instance, out StaffRecovery state))
        {
            state.Unstick(__instance, target, dt);
        }

        return false;
    }

    private static bool Restocker(StaffAgent __instance, float dt) =>
        !Recovery.TryGetValue(__instance, out StaffRecovery state)
        || StaffRestock.Tick(__instance, state, dt);

    private static bool GiveWayAtDoor(StaffAgent __instance, float dt, ref bool __result)
    {
        __result =
            Recovery.TryGetValue(__instance, out StaffRecovery state)
            && state.Doors.Tick(__instance, dt);
        return false;
    }

    private static bool MakeRoomFor(StaffAgent __instance, ref bool __result)
    {
        if (!__instance.Leaving)
        {
            return true;
        }

        __result = false;
        return false;
    }

    private static void JobChanged(StaffAgent __instance)
    {
        if (__instance.carrying == 0)
        {
            __instance.fromBox = null;
            __instance.hasFrom = false;
        }

        if (__instance.Job != StaffJob.Register)
        {
            __instance.onSale = null;
        }

        if (Recovery.TryGetValue(__instance, out StaffRecovery state))
        {
            state.ResetAttempts();
        }
    }
}

internal sealed class StaffRecovery
{
    private readonly NavMeshPath _path = new();
    private int _attempts;

    internal StaffDoorYield Doors { get; } = new();

    internal bool RestockExhausted => _attempts >= 3;

    internal void ResetAttempts() => _attempts = 0;

    internal void Unstick(StaffAgent staff, Vector3 target, float dt)
    {
        Vector3 position = staff.transform.position;
        if ((position - staff.lastPos).sqrMagnitude >= 0.0625f)
        {
            staff.stuck = 0f;
            staff.lastPos = position;
            ResetAttempts();
            return;
        }

        staff.stuck += dt;
        if (staff.stuck <= 6f)
        {
            return;
        }

        staff.stuck = 0f;
        StaffAgent.Unsticks++;
        if (!staff.Leaving && staff.Job == StaffJob.Restock)
        {
            _attempts++;
        }

        if (!RestockExhausted)
        {
            Repath(staff, target);
        }
    }

    private void Repath(StaffAgent staff, Vector3 target)
    {
        NavMeshAgent agent = staff.agent;
        if (agent == null || !agent.enabled || !agent.gameObject.activeInHierarchy)
        {
            return;
        }

        Vector3 position = staff.transform.position;
        if (agent.isOnNavMesh)
        {
            TryNudge(agent, position, target);
        }
        else if (!TryLocalSnap(agent, position))
        {
            return;
        }

        // A recovery move does not count as progress toward the current job.
        staff.lastPos = staff.transform.position;
        Vector3? destination = ShopNavMesh.Snap(target, 1f, agent.areaMask);
        if (
            agent.isOnNavMesh
            && destination is Vector3 point
            && SameLevel(target, point)
            && agent.CalculatePath(point, _path)
            && _path.status == NavMeshPathStatus.PathComplete
            && agent.SetPath(_path)
        )
        {
            agent.isStopped = false;
        }
    }

    private static bool TryLocalSnap(NavMeshAgent agent, Vector3 position)
    {
        Vector3? snap = ShopNavMesh.Snap(position, 1f, agent.areaMask);
        return snap is Vector3 point
            && ClearLocalMove(position, point)
            && agent.Warp(point)
            && agent.isOnNavMesh;
    }

    private static void TryNudge(NavMeshAgent agent, Vector3 position, Vector3 target)
    {
        Vector3 aim =
            agent.hasPath
            && !agent.pathPending
            && agent.pathStatus == NavMeshPathStatus.PathComplete
                ? agent.steeringTarget
                : target;
        Vector3 direction = aim - position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Vector3? snap = ShopNavMesh.Snap(
            position + direction.normalized * 0.32f,
            0.08f,
            agent.areaMask
        );
        if (snap is not Vector3 point)
        {
            return;
        }

        Vector3 offset = point - position;
        NavMeshQueryFilter filter = new()
        {
            agentTypeID = agent.agentTypeID,
            areaMask = agent.areaMask,
        };
        if (
            Arrival.IsLocalStaffNudge(new(offset.x, offset.y, offset.z))
            && ClearLocalMove(position, point)
            && !NavMesh.Raycast(agent.nextPosition, point, out _, filter)
        )
        {
            agent.Warp(point);
        }
    }

    private static bool ClearLocalMove(Vector3 from, Vector3 to) =>
        SameLevel(from, to)
        && !Physics.Linecast(
            from + Vector3.up * 0.35f,
            to + Vector3.up * 0.35f,
            ShopNavMesh.SourceMask,
            QueryTriggerInteraction.Ignore
        );

    private static bool SameLevel(Vector3 from, Vector3 to) =>
        string.Equals(PlanSpace.Level(from.y), PlanSpace.Level(to.y), StringComparison.Ordinal);
}
