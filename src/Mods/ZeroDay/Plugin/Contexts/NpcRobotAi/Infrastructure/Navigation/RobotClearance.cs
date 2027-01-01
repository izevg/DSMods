using System;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotClearance
{
    private const int RollMask =
        Physics.DefaultRaycastLayers
        & ~((1 << HsLayers.Player) | (1 << HsLayers.Held) | (1 << HsLayers.Inspect));
    private const int FloorMask = 1 << HsLayers.Default;
    private const float ProbeHeight = 0.13f;
    private const float ProbeRadius = 0.11f;
    private const float SweepLead = 0.045f;
    private const int MaxBufferLength = 256;

    private static RaycastHit[] s_sweepHits = new RaycastHit[32];
    private static Collider[] s_overlapHits = new Collider[32];
    private static RaycastHit[] s_floorHits = new RaycastHit[16];

    internal static bool IsIgnoredEntityCollider(Collider? collider)
    {
        if (collider == null || collider.isTrigger)
        {
            return true;
        }

        int layer = collider.gameObject.layer;
        if (layer is HsLayers.Player or HsLayers.Held or HsLayers.Inspect)
        {
            return true;
        }

        return collider.GetComponentInParent<FirstPersonController>() != null
            || collider.GetComponentInParent<CustomerAgent>() != null
            || collider.GetComponentInParent<StaffAgent>() != null
            || collider.GetComponentInParent<RobotVac>() != null;
    }

    internal static bool IsRampCollider(Collider? collider) =>
        collider != null && collider.name.StartsWith("ramp", StringComparison.OrdinalIgnoreCase);

    internal static bool TryFloorHeight(RobotVac robot, Vector3 point, out float surfaceY) =>
        TryFloorHeight(PlanSpace.FloorY(robot.Level), point, ignoreTransform: null, out surfaceY);

    internal static bool TryFloorHeight(
        float floorY,
        Vector3 point,
        Transform? ignoreTransform,
        out float surfaceY
    )
    {
        surfaceY = floorY + RobotDockGuard.FloorHoverOffset;
        int count = RaycastFloorNonAlloc(point + Vector3.up * 0.25f);
        float bestY = float.NegativeInfinity;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = s_floorHits[i];
            Collider? col = hit.collider;
            if (IsIgnoredEntityCollider(col))
            {
                continue;
            }

            if (ignoreTransform != null && col!.transform.IsChildOf(ignoreTransform))
            {
                continue;
            }

            if (
                IsRampCollider(col)
                && hit.point.y >= floorY - 0.18f
                && hit.point.y <= floorY + 0.10f
            )
            {
                return false;
            }

            if (
                RobotDockGuard.IsFlatFloorSupport(hit.normal.y, hit.point.y, floorY)
                && hit.point.y > bestY
            )
            {
                bestY = hit.point.y;
            }
        }

        if (float.IsNegativeInfinity(bestY))
        {
            return false;
        }

        surfaceY = bestY + RobotDockGuard.FloorHoverOffset;
        return true;
    }

    internal static bool CanRoll(
        RobotVac robot,
        Vector3 from,
        Vector3 to,
        bool dockLane,
        bool allowOffGridStart = false,
        bool hasJoinTarget = false,
        Vector3 joinTarget = default
    )
    {
        Vector3 delta = to - from;
        if (dockLane)
        {
            delta.y = 0f;
        }

        if (!HasSafeFloor(robot, from, to, dockLane, allowOffGridStart, hasJoinTarget, joinTarget))
        {
            return false;
        }

        Transform? exemptDock = dockLane && robot.dock != null ? robot.dock.transform : null;
        if (HasBlockingOverlap(from, exemptDock))
        {
            return false;
        }

        if (delta.sqrMagnitude < 0.000001f)
        {
            return true;
        }

        return !HasBlockingSweep(from, delta, exemptDock);
    }

    private static bool HasSafeFloor(
        RobotVac robot,
        Vector3 from,
        Vector3 to,
        bool dockLane,
        bool allowOffGridStart,
        bool hasJoinTarget,
        Vector3 joinTarget
    )
    {
        float floorY = PlanSpace.FloorY(robot.Level);
        Transform? dockTransform = dockLane && robot.dock != null ? robot.dock.transform : null;
        if (!TryFloorHeight(floorY, to, dockTransform, out _))
        {
            return false;
        }

        if (dockLane)
        {
            return true;
        }

        ShopGame? shop = robot.sys != null ? robot.sys.g : null;
        if (shop != null && !shop.ShopInteriorContains(to + Vector3.up * 0.3f))
        {
            return false;
        }

        if (!RobotFloorMap.TryGetGrid(robot, out RobotFloorGrid? grid) || grid == null)
        {
            return false;
        }

        Vector2 fromP = PlanSpace.FromUnity(from);
        Vector2 toP = PlanSpace.FromUnity(to);
        Planar fromPlan = new(fromP.x, fromP.y);
        Planar toPlan = new(toP.x, toP.y);

        if (grid.IsPointWalkable(fromPlan))
        {
            return grid.CanTraverseSegment(fromPlan, toPlan);
        }

        if (!allowOffGridStart || !HasContinuousFlatFloor(floorY, shop, from, to))
        {
            return false;
        }

        if (grid.IsPointWalkable(toPlan))
        {
            return grid.HasUnobstructedSupportSegment(fromPlan, toPlan);
        }

        if (!hasJoinTarget)
        {
            return false;
        }

        Vector2 targetP = PlanSpace.FromUnity(joinTarget);
        return grid.CanStepMonotonicEscape(fromPlan, toPlan, new Planar(targetP.x, targetP.y));
    }

    private static bool HasContinuousFlatFloor(
        float floorY,
        ShopGame? shop,
        Vector3 from,
        Vector3 to
    )
    {
        if (
            (shop != null && !shop.ShopInteriorContains(from + Vector3.up * 0.3f))
            || !TryFloorHeight(floorY, from, ignoreTransform: null, out _)
        )
        {
            return false;
        }

        Vector3 flatDelta = to - from;
        flatDelta.y = 0f;
        float distance = flatDelta.magnitude;
        int segments = Mathf.CeilToInt(distance / 0.04f);
        for (int i = 1; i < segments; i++)
        {
            float t = (float)i / segments;
            Vector3 sample = Vector3.Lerp(from, to, t);
            if (
                (shop != null && !shop.ShopInteriorContains(sample + Vector3.up * 0.3f))
                || !TryFloorHeight(floorY, sample, ignoreTransform: null, out _)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasBlockingOverlap(Vector3 from, Transform? exemptDock)
    {
        Vector3 probe = from + Vector3.up * ProbeHeight;
        int count = OverlapSphereNonAlloc(probe);
        if (count >= s_overlapHits.Length && s_overlapHits.Length >= MaxBufferLength)
        {
            return true;
        }

        for (int i = 0; i < count; i++)
        {
            Collider col = s_overlapHits[i];
            if (IsIgnoredEntityCollider(col))
            {
                continue;
            }

            if (exemptDock != null && col.transform.IsChildOf(exemptDock))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private static bool HasBlockingSweep(Vector3 from, Vector3 delta, Transform? exemptDock)
    {
        float distance = delta.magnitude;
        Vector3 dir = delta / distance;
        Vector3 origin = from + Vector3.up * ProbeHeight;
        int count = SphereCastNonAlloc(origin, dir, distance + SweepLead);
        if (count >= s_sweepHits.Length && s_sweepHits.Length >= MaxBufferLength)
        {
            return true;
        }

        for (int i = 0; i < count; i++)
        {
            Collider col = s_sweepHits[i].collider;
            if (IsIgnoredEntityCollider(col))
            {
                continue;
            }

            if (exemptDock != null && col.transform.IsChildOf(exemptDock))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private static int RaycastFloorNonAlloc(Vector3 origin)
    {
        while (true)
        {
            int count = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                s_floorHits,
                0.60f,
                FloorMask,
                QueryTriggerInteraction.Ignore
            );
            if (count < s_floorHits.Length || s_floorHits.Length >= MaxBufferLength)
            {
                return count;
            }

            s_floorHits = new RaycastHit[Math.Min(s_floorHits.Length * 2, MaxBufferLength)];
        }
    }

    private static int OverlapSphereNonAlloc(Vector3 origin)
    {
        while (true)
        {
            int count = Physics.OverlapSphereNonAlloc(
                origin,
                ProbeRadius,
                s_overlapHits,
                RollMask,
                QueryTriggerInteraction.Ignore
            );
            if (count < s_overlapHits.Length || s_overlapHits.Length >= MaxBufferLength)
            {
                return count;
            }

            s_overlapHits = new Collider[Math.Min(s_overlapHits.Length * 2, MaxBufferLength)];
        }
    }

    private static int SphereCastNonAlloc(Vector3 origin, Vector3 direction, float maxDistance)
    {
        while (true)
        {
            int count = Physics.SphereCastNonAlloc(
                origin,
                ProbeRadius,
                direction,
                s_sweepHits,
                maxDistance,
                RollMask,
                QueryTriggerInteraction.Ignore
            );
            if (count < s_sweepHits.Length || s_sweepHits.Length >= MaxBufferLength)
            {
                return count;
            }

            s_sweepHits = new RaycastHit[Math.Min(s_sweepHits.Length * 2, MaxBufferLength)];
        }
    }
}
