using System.Collections.Generic;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Characters;
using Hshop.Game.Depth;
using UnityEngine;
using UnityEngine.AI;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal sealed class StaffDoorYield
{
    private const float ZoneRadius = 2.2f;
    private readonly List<(Door Door, DoorYieldPair Pair)> _suppressed = new(16);
    private DoorYieldPair _waiting;

    internal bool Tick(StaffAgent staff, float dt)
    {
        Vector3 position = staff.transform.position;
        UpdateZone(position);
        var (door, other) = FindTraffic(staff, position);
        if (door == null || other == null)
        {
            Release(staff);
            _waiting = default;
            return false;
        }

        _waiting = _waiting.Advance(door.GetInstanceID(), other.GetInstanceID(), dt);
        if (_waiting.TimedOut)
        {
            _suppressed.Add((door, _waiting));
            Release(staff);
            _waiting = default;
            return false;
        }

        staff.WaitingAtDoor = true;
        staff.stuck = 0f;
        staff.lastPos = position;
        staff.agent.isStopped = true;
        staff.Mode(HsCustomerMotion.Mode.Idle);
        return true;
    }

    internal static void Release(StaffAgent staff)
    {
        if (staff.WaitingAtDoor && OnMesh(staff.agent))
        {
            staff.agent.isStopped = false;
        }

        staff.WaitingAtDoor = false;
        staff.doorWait = 0f;
    }

    private void UpdateZone(Vector3 position)
    {
        for (int i = _suppressed.Count - 1; i >= 0; i--)
        {
            Door door = _suppressed[i].Door;
            if (door == null || DoorDistance(door, position) > ZoneRadius)
            {
                _suppressed.RemoveAt(i);
            }
        }
    }

    private (Door? Door, StaffAgent? Other) FindTraffic(StaffAgent staff, Vector3 position)
    {
        if (staff.Leaving || staff.d.staff.agents.Count <= 1 || !HasPath(staff.agent))
        {
            return default;
        }

        bool inAlley = StorageSystem.InAlley(position);
        if (inAlley == StorageSystem.InAlley(staff.agent.destination))
        {
            return default;
        }

        for (int i = 0; i < Door.Live.Count; i++)
        {
            Door door = Door.Live[i];
            if (door == null || !door.FeelsItsWay || door.locked)
            {
                continue;
            }

            float distance = DoorDistance(door, position);
            if (distance >= 0.9f && distance <= ZoneRadius)
            {
                StaffAgent? other = PasserAt(staff, door, distance, inAlley);
                if (other != null)
                {
                    return (door, other);
                }
            }
        }

        return default;
    }

    private StaffAgent? PasserAt(StaffAgent staff, Door door, float distance, bool inAlley)
    {
        var roster = staff.d.roster.state.hired;
        int order = roster.IndexOf(staff.member);
        var agents = staff.d.staff.agents;
        for (int i = 0; i < roster.Count; i++)
        {
            StaffMember member = roster[i];
            if (
                i == order
                || member == null
                || !agents.TryGetValue(member.id, out StaffAgent other)
                || other == null
                || other == staff
                || other.Leaving
                || IsSuppressed(door, other)
            )
            {
                continue;
            }

            float otherDistance = DoorDistance(door, other.transform.position);
            bool hasPriority =
                otherDistance < distance - 0.05f
                || (Mathf.Abs(otherDistance - distance) <= 0.05f && i < order);
            if (UsesDoor(other, otherDistance, inAlley, hasPriority))
            {
                return other;
            }
        }

        return null;
    }

    private bool IsSuppressed(Door door, StaffAgent other)
    {
        for (int i = 0; i < _suppressed.Count; i++)
        {
            if (
                _suppressed[i]
                    .Pair.Suppresses(door.GetInstanceID(), other.GetInstanceID(), inDoorZone: true)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool UsesDoor(StaffAgent other, float distance, bool inAlley, bool hasPriority)
    {
        if (!OnMesh(other.agent) || other.WaitingAtDoor)
        {
            return false;
        }

        if (distance < 0.9f && other.agent.velocity.sqrMagnitude > 0.01f)
        {
            return true;
        }

        return distance < 2.6f
            && hasPriority
            && other.agent.hasPath
            && StorageSystem.InAlley(other.transform.position) != inAlley
            && StorageSystem.InAlley(other.agent.destination) == inAlley;
    }

    private static bool HasPath(NavMeshAgent agent) => OnMesh(agent) && agent.hasPath;

    private static bool OnMesh(NavMeshAgent agent) =>
        agent != null && agent.enabled && agent.isOnNavMesh;

    private static float DoorDistance(Door door, Vector3 position)
    {
        door.ShutLeaf(out Vector3 centre, out _);
        Vector3 delta = centre - position;
        return Mathf.Abs(delta.y) <= 1.5f
            ? Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z)
            : float.PositiveInfinity;
    }
}
