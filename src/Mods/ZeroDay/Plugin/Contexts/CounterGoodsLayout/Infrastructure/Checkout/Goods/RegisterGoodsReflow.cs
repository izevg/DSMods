using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using static DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterMoveAdapter;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static partial class RegisterGoods
{
    private static bool ArrangeInitial(Register register, RegisterState state)
    {
        if (!CollectUnscannedSpecs(register, state, dropIn: true))
        {
            return false;
        }

        state.Unscanned.Clear();
        List<CounterItem> items = state.ActiveItemsScratch;
        if (items.Count == 0)
        {
            return true;
        }

        IReadOnlyList<CounterPlacement> planned = CounterLayoutPlanner.PlanUnscanned(
            state.SpecsScratch,
            state.Surface,
            reservedObstacles: null
        );
        if (planned.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < planned.Count; i++)
        {
            state.Unscanned[planned[i].LineIndex] = planned[i];
        }

        return (planned.Count == items.Count || CanStageBoxReserve(state, items))
            && ApplyInitialDropInPlan(register, state, items, planned);
    }

    private static bool CanStageBoxReserve(RegisterState state, List<CounterItem> items)
    {
        // Reserve is for stock in rigid packaging that can still be offered individually.
        foreach (CounterItem item in items)
        {
            if (state.Unscanned.ContainsKey(item.line))
            {
                continue;
            }

            if (
                item.product.Format
                    is not (
                        ProductFormat.Figure
                        or ProductFormat.DakimakuraPack
                        or ProductFormat.Game
                        or ProductFormat.TcgBox
                    )
                || CounterLayoutPlanner
                    .PlanIncrementalUnscanned(
                        [],
                        [],
                        [state.GeometryByLine[item.line].Spec],
                        state.Surface
                    )
                    .Count == 0
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool CollectUnscannedSpecs(Register register, RegisterState state, bool dropIn)
    {
        CheckoutSession? session = register.Session;
        if (session is null)
        {
            return false;
        }

        List<CounterItem> items = state.ActiveItemsScratch;
        List<CounterItemSpec> specs = state.SpecsScratch;
        items.Clear();
        specs.Clear();
        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem candidate = register.items[i];
            if (
                candidate == null
                || candidate.product == null
                || (uint)candidate.line >= (uint)session.Lines.Count
                || session.Lines[candidate.line].scanned
            )
            {
                continue;
            }

            items.Add(candidate);
            CounterProductGeometry geom = GetGeometry(state, candidate);
            if (dropIn && !FitsByItself(geom.Spec, state.Surface.SupportBounds))
            {
                return false;
            }

            specs.Add(geom.Spec);
        }

        return true;
    }

    private static bool ApplyInitialDropInPlan(
        Register register,
        RegisterState state,
        List<CounterItem> items,
        IReadOnlyList<CounterPlacement> plan
    )
    {
        float revealHeight = RevealHeightMeters;
        for (int i = 0; i < plan.Count; i++)
        {
            if (
                !CounterFlightPlanner.TryComputeVerticalRevealHeight(
                    plan[i],
                    revealHeight,
                    [],
                    state.Surface,
                    out revealHeight
                )
            )
            {
                return false;
            }
        }

        // Lower items move first so their supports cannot be crossed by a descending upper item.
        var revealOrder = new List<CounterPlacement>(plan);
        revealOrder.Sort(
            static (a, b) =>
            {
                int height = a.BaseUp.CompareTo(b.BaseUp);
                return height != 0 ? height : a.LineIndex.CompareTo(b.LineIndex);
            }
        );
        float stagger = Mathf.Min(0.14f, 1.2f / revealOrder.Count);
        for (int i = 0; i < revealOrder.Count; i++)
        {
            if (!CheckBasketStillOwned(register, state))
            {
                return false;
            }

            RevealInitialItem(register, state, revealOrder[i], revealHeight, 0.12f + i * stagger);
        }

        for (int i = 0; i < items.Count; i++)
        {
            CounterItem item = items[i];
            if (state.Unscanned.ContainsKey(item.line))
            {
                continue;
            }

            if (!CheckBasketStillOwned(register, state))
            {
                return false;
            }

            HoldInReserve(register, state, item);
        }

        return CheckBasketStillOwned(register, state);
    }

    private static void RevealInitialItem(
        Register register,
        RegisterState state,
        CounterPlacement slot,
        float revealHeight,
        float delay
    )
    {
        CounterItem item = state.ItemsByLine[slot.LineIndex];
        CounterProductGeometry geom = state.GeometryByLine[slot.LineIndex];
        (Vector3 pos, Quaternion rot) = geom.WorldPose(register, slot);
        WriteRestPose(state, item, (pos, rot));
        item.transform.SetPositionAndRotation(pos + Vector3.up * revealHeight, rot);
        // Unity may normalize the quaternion written to the Transform.
        var origin = ActualPose(item.transform);
        CounterMove? move = CounterMove.Go(
            item.gameObject,
            pos,
            rot,
            RevealDurationSeconds,
            delay,
            0f
        );
        TrackMotion(state, item, move, origin);
    }

    private static void HoldInReserve(Register register, RegisterState state, CounterItem item)
    {
        GameObject go = item.gameObject;
        state.ActiveMotions.Remove(item.line);
        CancelTrackedMotion(go, state);
        CounterMove.Stop(go);
        Vector3 position = ReservePosition(register, item);
        WriteRestPose(state, item, (position, item.restRot));
        item.transform.SetPositionAndRotation(position, item.restRot);
        TrackMotion(state, item, go.GetComponent<CounterMove>(), ActualPose(item.transform));
    }

    private static Vector3 ReservePosition(Register register, CounterItem item) =>
        register.GoodsSpot - Vector3.up * (10f + item.line);

    private static void ReflowUnscannedIncremental(
        Register register,
        RegisterState state,
        float reflowDelay
    )
    {
        if (!CollectUnscannedSpecs(register, state, dropIn: false))
        {
            return;
        }

        bool hasReserve = state.Unscanned.Count < state.ActiveItemsScratch.Count;
        List<CounterPlacement> destinations = CollectScannedValues(state);
        PartitionUnscannedItems(register, state, destinations, reflowDelay);
        if (state.PendingItemsScratch.Count == 0)
        {
            return;
        }

        IReadOnlyList<CounterPlacement> newlyPlaced = PlanPendingReflow(state, destinations);
        // A displacement can send a pending reveal back to reserve. If nothing is
        // visible after the incremental pass, give the full planner a chance to open a slot.
        bool noVisibleItems = newlyPlaced.Count == 0 && state.KeptPlacementsScratch.Count == 0;
        if ((!hasReserve || noVisibleItems) && newlyPlaced.Count != state.PendingItemsScratch.Count)
        {
            state.SpecsScratch.Clear();
            foreach (CounterItem item in state.ActiveItemsScratch)
            {
                state.SpecsScratch.Add(state.GeometryByLine[item.line].Spec);
            }

            IReadOnlyList<CounterPlacement> fullReflow = CounterLayoutPlanner.PlanUnscanned(
                state.SpecsScratch,
                state.Surface,
                destinations
            );
            if (
                fullReflow.Count == state.ActiveItemsScratch.Count
                || (noVisibleItems && fullReflow.Count > 0)
            )
            {
                newlyPlaced = fullReflow;
                state.PendingItemsScratch.Clear();
                state.PendingItemsScratch.AddRange(state.ActiveItemsScratch);
            }
        }

        ApplyIncrementalReflowPlacements(register, state, newlyPlaced, reflowDelay);
    }

    private static bool CanFitIncrementalReflow(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations
    )
    {
        if (!CollectUnscannedSpecs(register, state, dropIn: false))
        {
            return false;
        }

        // Test the same partition and planner the committed scan will use.
        PartitionUnscannedItems(register, state, destinations, settleDelay: null);
        return PlanPendingReflow(state, destinations).Count == state.PendingItemsScratch.Count;
    }

    private static IReadOnlyList<CounterPlacement> PlanDisplacements(
        Register register,
        RegisterState state,
        HashSet<int> displaced,
        CounterPlacement? scanOrigin,
        CounterPlacement scanTarget,
        IReadOnlyList<CounterPlacement> lifted
    )
    {
        if (displaced.Count == 0)
        {
            return [];
        }

        List<CounterPlacement> destinations = ScanDestinations(state, scanTarget, lifted);
        if (scanOrigin is { } occupied)
        {
            // The incoming item still occupies this slot until the displacement clears its path.
            destinations.Add(occupied);
        }

        CollectDisplacedSpecs(register, state, displaced);
        IReadOnlyList<CounterPlacement> placements = CounterLayoutPlanner.PlanIncrementalUnscanned(
            state.KeptPlacementsScratch,
            state.KeptSpecsScratch,
            state.SpecsScratch,
            state.Surface,
            destinations
        );
        if (placements.Count != state.SpecsScratch.Count)
        {
            destinations.AddRange(state.KeptPlacementsScratch);
            placements = CounterLayoutPlanner.PlanUnscanned(
                state.SpecsScratch,
                state.Surface,
                destinations
            );
        }

        return placements;
    }

    private static void ApplyDisplacements(
        Register register,
        RegisterState state,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> placements,
        CounterPlacement? scanOrigin
    )
    {
        foreach (int line in displaced)
        {
            if (!placements.Any(target => target.LineIndex == line))
            {
                // Some destinations only fit after the incoming item leaves its origin.
                // Vacate the bagging slot now and let post-scan reflow reveal these items.
                HoldInReserve(register, state, state.ItemsByLine[line]);
                state.Unscanned.Remove(line);
            }
        }

        foreach (CounterPlacement target in placements)
        {
            CounterItem item = state.ItemsByLine[target.LineIndex];
            state.Unscanned[item.line] = target;
            LaunchReflowItem(
                register,
                state,
                item,
                state.GeometryByLine[item.line],
                target,
                fromReserve: false,
                reflowDelay: 0f,
                otherOrigin: scanOrigin
            );
        }
    }

    private static void CollectDisplacedSpecs(
        Register register,
        RegisterState state,
        HashSet<int> displaced
    )
    {
        state.KeptPlacementsScratch.Clear();
        state.KeptSpecsScratch.Clear();
        state.SpecsScratch.Clear();
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Unscanned)
        {
            int line = pair.Key;
            CounterItemSpec spec = state.GeometryByLine[line].Spec;
            if (!displaced.Contains(line))
            {
                state.KeptPlacementsScratch.Add(pair.Value);
                state.KeptSpecsScratch.Add(spec);
            }
            else if (!IsItemBelowTable(register, state.ItemsByLine[line]))
            {
                state.SpecsScratch.Add(spec);
            }
        }
    }

    private static IReadOnlyList<CounterPlacement> PlanPendingReflow(
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations
    )
    {
        state.SpecsScratch.Clear();
        foreach (CounterItem item in state.PendingItemsScratch)
        {
            state.SpecsScratch.Add(GetGeometry(state, item).Spec);
        }

        return CounterLayoutPlanner.PlanIncrementalUnscanned(
            state.KeptPlacementsScratch,
            state.KeptSpecsScratch,
            state.SpecsScratch,
            state.Surface,
            destinations
        );
    }

    private static void PartitionUnscannedItems(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        float? settleDelay
    )
    {
        List<CounterItem> pendingItems = state.PendingItemsScratch;
        List<CounterPlacement> keptPlacements = state.KeptPlacementsScratch;
        List<CounterItemSpec> keptSpecs = state.KeptSpecsScratch;
        pendingItems.Clear();
        keptPlacements.Clear();
        keptSpecs.Clear();

        var candidates = state.SettleCandidates;
        candidates.Clear();
        foreach (CounterItem item in state.ActiveItemsScratch)
        {
            if (
                state.Unscanned.TryGetValue(item.line, out CounterPlacement slot)
                && item.restPos.y >= register.TopY - 1f
            )
            {
                candidates.Add((item, slot));
            }
            else
            {
                if (settleDelay.HasValue)
                {
                    state.Unscanned.Remove(item.line);
                }

                pendingItems.Add(item);
            }
        }

        candidates.Sort(static (a, b) => a.Slot.BaseUp.CompareTo(b.Slot.BaseUp));
        foreach ((CounterItem item, CounterPlacement oldSlot) in candidates)
        {
            CounterPlacement slot = CounterStackSettle.InColumn(
                oldSlot,
                keptPlacements,
                destinations
            );
            bool clear = IsUnscannedSlotStillClear(state.Surface, slot, destinations);
            if (clear && slot != oldSlot && settleDelay is { } delay)
            {
                clear = ReflowInColumn(register, state, item, oldSlot, slot, delay);
            }

            if (!clear)
            {
                if (settleDelay.HasValue)
                {
                    state.Unscanned.Remove(item.line);
                }

                pendingItems.Add(item);
                continue;
            }

            keptPlacements.Add(slot);
            keptSpecs.Add(GetGeometry(state, item).Spec);
        }

        candidates.Clear();
    }

    private static bool IsUnscannedSlotStillClear(
        CounterSurface surface,
        CounterPlacement slot,
        IReadOnlyList<CounterPlacement> destinations,
        int ownLine = -1
    )
    {
        if (!surface.IsPlacementValid(slot))
        {
            return false;
        }

        for (int i = 0; i < destinations.Count; i++)
        {
            if (destinations[i].LineIndex != ownLine && PlacementsCollide(slot, destinations[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void ApplyIncrementalReflowPlacements(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> newlyPlaced,
        float reflowDelay
    )
    {
        var placedByLine = new Dictionary<int, CounterPlacement>(newlyPlaced.Count);
        for (int i = 0; i < newlyPlaced.Count; i++)
        {
            placedByLine[newlyPlaced[i].LineIndex] = newlyPlaced[i];
        }

        List<CounterItem> pending = state.PendingItemsScratch;
        for (int i = 0; i < pending.Count; i++)
        {
            CounterItem item = pending[i];
            if (!placedByLine.TryGetValue(item.line, out CounterPlacement target))
            {
                if (item.restPos.y >= register.TopY - 1f)
                {
                    HoldInReserve(register, state, item);
                }

                continue;
            }

            state.Unscanned[item.line] = target;
            CounterProductGeometry geom = GetGeometry(state, item);
            bool fromReserve = IsItemBelowTable(register, item);
            LaunchReflowItem(register, state, item, geom, target, fromReserve, reflowDelay);
        }
    }

    private static void LaunchReflowItem(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterProductGeometry geom,
        CounterPlacement target,
        bool fromReserve,
        float reflowDelay,
        CounterPlacement? otherOrigin = null
    )
    {
        if (fromReserve)
        {
            if (TryLaunchVerticalReveal(register, item, geom, state, target, reflowDelay) is null)
            {
                state.Unscanned.Remove(item.line);
                HoldInReserve(register, state, item);
            }

            return;
        }

        CounterPlacement current = geom.CurrentPlacement(register, item, target);
        List<CounterPlacement> obstacles = CollectObstacles(register, state, item.line, null);
        if (otherOrigin is { } occupied)
        {
            obstacles.Add(occupied);
        }

        CounterFlightPlan flight = CounterFlightPlanner.PlanScanFlight(
            current,
            target,
            obstacles,
            startDelay: 0f,
            inserted: false,
            surface: state.Surface
        );
        if (flight.IsValid && !MustVacateBeforeRetargeting(state, current))
        {
            CounterBox3D swept = CounterFlightPlanner.ComputePlanSweptBox(flight);
            if (ComputeConflictDelay(state, item.line, swept) <= 0.0001f)
            {
                WriteRestPose(state, item, geom.WorldPose(register, target));
                LaunchScanFlight(register, item, geom, state, flight);
                state.ActiveMotions[item.line] = new ActiveMotion(
                    item,
                    swept,
                    current,
                    target,
                    originOccupiedWhileDelayed: false
                );
                return;
            }
        }

        // Lateral path crosses counter equipment or an active scan flight: evacuate cleanly
        // via a checked vertical reveal directly above the new slot instead of sweeping across props.
        if (
            TryLaunchVerticalReveal(register, item, geom, state, target, 0f, current, otherOrigin)
            is null
        )
        {
            state.Unscanned.Remove(item.line);
            HoldInReserve(register, state, item);
        }
    }

    private static void SettleCounterStacks(Register register, RegisterState state, float delay)
    {
        if (state.ScannedAtCounter.Count == 0)
        {
            return;
        }

        // An unscanned item can rest on a scanned-at-counter item. Settle both groups
        // bottom first so each placement sees its support's updated height.
        List<CounterPlacement> destinations = CollectScannedValues(state);
        destinations.AddRange(state.Unscanned.Values);
        var stack = state.SettleCandidates;
        foreach (CounterPlacement slot in destinations)
        {
            if (
                slot.BaseUp > 0.0005f
                && (
                    state.Unscanned.ContainsKey(slot.LineIndex)
                    || state.ScannedAtCounter.ContainsKey(slot.LineIndex)
                )
            )
            {
                stack.Add((state.ItemsByLine[slot.LineIndex], slot));
            }
        }

        stack.Sort(static (a, b) => a.Slot.BaseUp.CompareTo(b.Slot.BaseUp));
        foreach ((CounterItem item, CounterPlacement oldSlot) in stack)
        {
            CounterPlacement target = CounterStackSettle.InColumn(oldSlot, destinations);
            if (
                target != oldSlot
                && IsUnscannedSlotStillClear(state.Surface, target, destinations, oldSlot.LineIndex)
                && ReflowInColumn(register, state, item, oldSlot, target, delay)
            )
            {
                destinations[destinations.IndexOf(oldSlot)] = target;
            }
        }

        stack.Clear();
    }

    private static bool ReflowInColumn(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterPlacement oldSlot,
        CounterPlacement target,
        float delay
    )
    {
        CounterProductGeometry geometry = GetGeometry(state, item);
        bool inReserve = IsItemBelowTable(register, item);
        CounterPlacement current = geometry.CurrentPlacement(register, item, oldSlot);
        bool scanned = state.ScannedAtCounter.ContainsKey(item.line);
        if (
            !inReserve
            && IsAlignedWithSlot(current, oldSlot)
            && TrySettleVertically(register, state, item, current, target, delay)
        )
        {
            CommitColumnTarget(state, target, scanned);
            return true;
        }
        if (scanned)
        {
            if (
                TryLaunchVerticalReveal(
                    register,
                    item,
                    geometry,
                    state,
                    target,
                    delay,
                    inReserve ? null : current
                )
                is null
            )
            {
                return false;
            }
        }
        else
        {
            state.Unscanned[item.line] = target;
            LaunchReflowItem(register, state, item, geometry, target, inReserve, delay);
            return state.Unscanned.ContainsKey(item.line);
        }

        CommitColumnTarget(state, target, scanned);
        return true;
    }

    private static void CommitColumnTarget(
        RegisterState state,
        CounterPlacement target,
        bool scanned
    )
    {
        if (scanned)
        {
            state.ScannedAtCounter[target.LineIndex] = target;
            state.Scanned[target.LineIndex] = target;
        }
        else
        {
            state.Unscanned[target.LineIndex] = target;
        }
    }

    private static bool IsAlignedWithSlot(CounterPlacement current, CounterPlacement slot) =>
        Mathf.Abs(current.CenterX - slot.CenterX) <= 0.0001f
        && Mathf.Abs(current.CenterY - slot.CenterY) <= 0.0001f
        && Mathf.Abs(Mathf.DeltaAngle(current.YawDeg, slot.YawDeg)) <= 0.01f;

    private static bool TrySettleVertically(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterPlacement oldSlot,
        CounterPlacement updated,
        float settleDelay
    )
    {
        CounterBox3D settleSwept = UnionBox(
            CounterFlightPlanner.RestingBox(oldSlot),
            CounterFlightPlanner.RestingBox(updated)
        );
        if (
            MustVacateBeforeRetargeting(state, oldSlot)
            || state.Surface.IntersectsAnyObstacle(settleSwept, lateralOverride: 0f)
            || CollectObstacles(
                    register,
                    state,
                    item.line,
                    excludedLines: null,
                    includeDelayedOrigins: false,
                    useMotionTargets: true
                )
                .Any(obstacle =>
                    settleSwept.Intersects(CounterFlightPlanner.RestingBox(obstacle), 0.0001f)
                )
        )
        {
            return false;
        }

        float delay = Mathf.Max(settleDelay, ComputeConflictDelay(state, item.line, settleSwept));
        (Vector3 pos, Quaternion rot) = GetGeometry(state, item).WorldPose(register, updated);
        WriteRestPose(state, item, (pos, rot));
        CancelTrackedMotion(item.gameObject, state);
        var origin = ActualPose(item.transform);
        TrackMotion(
            state,
            item,
            CounterMove.Go(item.gameObject, pos, rot, 0.16f, delay, 0f),
            origin
        );
        state.ActiveMotions[item.line] = new ActiveMotion(
            item,
            settleSwept,
            oldSlot,
            updated,
            originOccupiedWhileDelayed: delay > 0f
        );
        return true;
    }

    private static bool NeedsUnscannedReflow(
        Register register,
        RegisterState state,
        CounterPlacement? newScanned
    )
    {
        CheckoutSession? session = register.Session;
        if (session is null)
        {
            return false;
        }

        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem candidate = register.items[i];
            if (
                candidate == null
                || candidate.product == null
                || (uint)candidate.line >= (uint)session.Lines.Count
                || session.Lines[candidate.line].scanned
            )
            {
                continue;
            }

            if (
                !state.Unscanned.TryGetValue(candidate.line, out CounterPlacement slot)
                || candidate.restPos.y < register.TopY - 1f
            )
            {
                return true;
            }

            if (newScanned is { } scanned && PlacementsCollide(slot, scanned))
            {
                return true;
            }

            if (
                slot.BaseUp > 0.0005f
                && !state.Unscanned.Values.Any(below => CounterStackSettle.Supports(slot, below))
                && !state.Scanned.Values.Any(below => CounterStackSettle.Supports(slot, below))
                && !(newScanned is { } support && CounterStackSettle.Supports(slot, support))
            )
            {
                return true;
            }
        }

        return false;
    }
}
