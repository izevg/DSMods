using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Characters;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using NumericsVector = System.Numerics.Vector3;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class StaffRestock
{
    private const float SourceTolerance = 0.44f;
    private const float SlotTolerance = 0.38f;
    private const int RackRecheckFrames = 15;
    private static readonly ConditionalWeakTable<StockBox, CachedRackSpot> RackSpots = new();

    private sealed class CachedRackSpot
    {
        internal StorageRack? Rack { get; set; }
        internal Transform? Spot { get; set; }
        internal bool WasRacked { get; set; }
        internal int RackCount { get; set; }
        internal NumericsVector BoxPosition { get; set; }
        internal int NextRecheckFrame { get; set; }
    }

    // Return true when the original animation and inventory logic can run.
    internal static bool Tick(StaffAgent staff, StaffRecovery recovery, float dt) =>
        staff.rs switch
        {
            StaffAgent.RState.ToSource or StaffAgent.RState.Opening or StaffAgent.RState.Taking =>
                SourceTick(staff, recovery, dt),
            StaffAgent.RState.ToSlot or StaffAgent.RState.Placing => SlotTick(staff, recovery, dt),
            _ => ResetIdle(recovery),
        };

    private static bool SourceTick(StaffAgent staff, StaffRecovery recovery, float dt)
    {
        StockBox source = staff.source;
        if (
            source == null
            || source.Empty
            || source.IsHeld
            || staff.slot == null
            || !staff.slot.isActiveAndEnabled
        )
        {
            Abort(staff, recovery);
            return false;
        }

        Vector3 approach = BoxApproach(staff, source, out bool racked);
        if (!AtWorkPoint(staff, approach, SourceTolerance))
        {
            staff.rs = StaffAgent.RState.ToSource;
            Walk(staff, recovery, approach, dt, HsCustomerMotion.Mode.Walk);
            return false;
        }

        if (staff.rs != StaffAgent.RState.ToSource)
        {
            return true;
        }

        recovery.ResetAttempts();
        StopAtWorkPoint(staff);
        if (source.Opened || racked)
        {
            staff.StartTaking();
        }
        else
        {
            staff.rs = StaffAgent.RState.Opening;
            staff.openedIt = false;
            staff.actTimer = 0.45f;
            staff.Status("Opening a delivery", "届いた箱を開封中");
        }

        return false;
    }

    private static bool SlotTick(StaffAgent staff, StaffRecovery recovery, float dt)
    {
        if (staff.slot == null || !staff.slot.isActiveAndEnabled)
        {
            Abort(staff, recovery);
            return false;
        }

        Vector3 approach = StaffAgent.SlotFront(staff.slot);
        if (!AtWorkPoint(staff, approach, SlotTolerance))
        {
            staff.rs = StaffAgent.RState.ToSlot;
            Walk(staff, recovery, approach, dt, HsCustomerMotion.Mode.WalkCarry);
            return false;
        }

        if (staff.rs == StaffAgent.RState.Placing)
        {
            return true;
        }

        recovery.ResetAttempts();
        StopAtWorkPoint(staff);
        staff.StartPlacing();
        return false;
    }

    private static void StopAtWorkPoint(StaffAgent staff)
    {
        if (staff.agent != null && staff.agent.enabled && staff.agent.isOnNavMesh)
        {
            staff.agent.isStopped = true;
        }
    }

    private static bool AtWorkPoint(StaffAgent staff, Vector3 point, float tolerance)
    {
        Vector3 from = staff.transform.position;
        Vector3 offset = point - from;
        return string.Equals(
                PlanSpace.Level(from.y),
                PlanSpace.Level(point.y),
                StringComparison.Ordinal
            )
            && Arrival.AtWorkPoint(new NumericsVector(offset.x, offset.y, offset.z), tolerance)
            && !Physics.Linecast(
                from + Vector3.up * 0.3f,
                point + Vector3.up * 0.3f,
                ShopNavMesh.SourceMask,
                QueryTriggerInteraction.Ignore
            );
    }

    private static Vector3 BoxApproach(StaffAgent staff, StockBox source, out bool racked)
    {
        Vector3 box = source.transform.position;
        CachedRackSpot location = RackSpots.GetValue(source, static _ => new CachedRackSpot());
        UpdateRackSpot(source, location, box);
        racked = location.WasRacked;
        if (location.Rack is { } rack && location.Spot is { } spot)
        {
            Transform rackTransform = rack.transform;
            Vector3 point = spot.position;
            point.y = rackTransform.position.y;
            return point + rackTransform.forward * 0.55f;
        }

        Vector3 direction = StorageSystem.InAlley(box)
            ? StorageSystem.AlleyCentre - box
            : Vector3.zero;
        direction.y = 0f;
        box.y = ShopWorld.FloorY(box.y);
        if (direction.sqrMagnitude > 0.04f)
        {
            return box + direction.normalized * 0.65f;
        }

        direction = staff.transform.position - box;
        direction.y = 0f;
        return box
            + (direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward) * 0.6f;
    }

    private static void UpdateRackSpot(StockBox source, CachedRackSpot location, Vector3 box)
    {
        int frame = Time.frameCount;
        var position = new NumericsVector(box.x, box.y, box.z);
        bool recheck =
            location.RackCount != StorageRack.All.Count
            || NumericsVector.DistanceSquared(position, location.BoxPosition) > 1e-6f
            || frame >= location.NextRecheckFrame;
        if (!recheck && IsRackSpotCurrent(source, location))
        {
            return;
        }

        FindRackSpot(source, location);
        location.BoxPosition = position;
        location.RackCount = StorageRack.All.Count;
        location.NextRecheckFrame = frame + RackRecheckFrames;
    }

    private static bool IsRackSpotCurrent(StockBox source, CachedRackSpot location)
    {
        return !location.WasRacked
            || (
                location.Rack != null
                && location.Rack.isActiveAndEnabled
                && location.Spot != null
                && ReferenceEquals(location.Rack.SpotOf(source), location.Spot)
            );
    }

    private static void FindRackSpot(StockBox source, CachedRackSpot location)
    {
        foreach (StorageRack rack in StorageRack.All)
        {
            if (rack == null || !rack.isActiveAndEnabled)
            {
                continue;
            }

            Transform spot = rack.SpotOf(source);
            if (spot != null)
            {
                location.Rack = rack;
                location.Spot = spot;
                location.WasRacked = true;
                return;
            }
        }

        location.Rack = null;
        location.Spot = null;
        location.WasRacked = false;
    }

    private static void Walk(
        StaffAgent staff,
        StaffRecovery recovery,
        Vector3 approach,
        float dt,
        HsCustomerMotion.Mode mode
    )
    {
        staff.Go(approach);
        recovery.Unstick(staff, approach, dt);
        if (recovery.RestockExhausted)
        {
            Abort(staff, recovery);
            return;
        }

        staff.Mode(mode);
    }

    private static void Abort(StaffAgent staff, StaffRecovery recovery)
    {
        if (!StaffCarryReturn.Settle(staff))
        {
            recovery.ResetAttempts();
            return;
        }

        staff.rs = StaffAgent.RState.Idle;
        staff.task = null;
        staff.source = null;
        staff.slot = null;
        staff.planWait = 0f;
        staff.planTimer = 2f;
        recovery.ResetAttempts();
    }

    private static bool ResetIdle(StaffRecovery recovery)
    {
        recovery.ResetAttempts();
        return true;
    }
}
