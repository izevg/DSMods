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
    private const float RevealHeightMeters = 0.16f;

    private const float RevealDurationSeconds = 0.22f;

    private const float ConflictPaddingSeconds = 0.02f;

    private const float ReserveHeightThresholdMeters = 0.02f;

    internal static bool PermitDelayedLaunch(Register? register)
    {
        if (
            register is null
            || !States.TryGetValue(register, out RegisterState state)
            || state.Session is null
        )
        {
            return true;
        }

        if (register.Session is not null && CheckBasketStillOwned(register, state))
        {
            return true;
        }

        Clear(register);
        return false;
    }

    private static float ResolveUnderpassOrFallback(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        BaggingPackerSnapshot snapshot,
        bool isFromReserve,
        CounterPlacement plannedStart,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted,
        int pendingLargeFlats,
        List<CounterPlacement> externalUnscanned,
        out CounterPlacement? placedScanned
    )
    {
        if (
            TryLaunchTransactionalUnderpass(
                register,
                item,
                geometry,
                state,
                isFromReserve,
                plannedStart,
                placement,
                lifted,
                out float underpassDuration
            )
        )
        {
            placedScanned = placement;
            return underpassDuration;
        }

        state.Packer.RestoreSnapshot(snapshot);
        if (
            !state.Packer.TryPlaceWithoutInsertion(
                geometry.Spec,
                out CounterPlacement fallbackPlacement,
                pendingLargeFlats,
                externalUnscanned
            )
        )
        {
            placedScanned = null;
            StowOverflowItem(item, state);
            return 0f;
        }

        if (!CanKeepUnscannedVisible(register, state, fallbackPlacement, []))
        {
            state.Packer.RestoreSnapshot(snapshot);
            return KeepScanAtCounter(
                register,
                item,
                state,
                isFromReserve ? null : plannedStart,
                out placedScanned
            );
        }

        return FinalizeNonUnderpassScan(
            register,
            item,
            geometry,
            state,
            isFromReserve,
            plannedStart,
            fallbackPlacement,
            snapshot,
            out placedScanned
        );
    }

    private static float? LaunchStandardScanMove(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        CounterPlacement startPlacement,
        CounterPlacement placement
    )
    {
        // A conflicting track can finish before launch. Its destination must already be
        // clear of this route; the conflict delay accounts for its origin and transit.
        List<CounterPlacement> obstacles = CollectObstacles(
            register,
            state,
            item.line,
            excludedLines: null,
            includeDelayedOrigins: false,
            useMotionTargets: true
        );
        CounterFlightPlan flight = CounterFlightPlanner.PlanScanFlight(
            startPlacement,
            placement,
            obstacles,
            startDelay: 0f,
            inserted: false,
            surface: state.Surface
        );
        if (!flight.IsValid || MustVacateBeforeRetargeting(state, startPlacement))
        {
            return TryLaunchVerticalReveal(
                register,
                item,
                geometry,
                state,
                placement,
                baseDelay: 0f,
                originIfVisible: startPlacement
            );
        }

        CounterBox3D swept = CounterFlightPlanner.ComputePlanSweptBox(flight);
        float conflictDelay = ComputeConflictDelay(state, item.line, swept);
        if (conflictDelay > 0f)
        {
            flight = ShiftFlightDelay(flight, conflictDelay);
        }

        WriteRestPose(state, item, geometry.WorldPose(register, placement));
        LaunchScanFlight(register, item, geometry, state, flight);
        state.ActiveMotions[item.line] = new ActiveMotion(
            item,
            swept,
            startPlacement,
            placement,
            originOccupiedWhileDelayed: conflictDelay > 0f
        );
        return flight.ReflowDelay;
    }

    private static bool TryLaunchTransactionalUnderpass(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        bool isFromReserve,
        CounterPlacement plannedStart,
        CounterPlacement targetPlacement,
        IReadOnlyList<CounterPlacement> lifted,
        out float totalDuration
    )
    {
        totalDuration = 0f;
        CounterPlacement startPlacement = isFromReserve
            ? targetPlacement
            : geometry.CurrentPlacement(register, item, plannedStart);
        if (!isFromReserve && MustVacateBeforeRetargeting(state, startPlacement))
        {
            return false;
        }

        HashSet<int> displaced = CollectTargetOverlappingUnscanned(state, targetPlacement);
        CounterPlacement? origin = isFromReserve ? null : startPlacement;
        var relocations = PlanDisplacements(
            register,
            state,
            displaced,
            origin,
            targetPlacement,
            lifted
        );
        CounterUnderpassPlan plan = BuildValidatedUnderpassPlan(
            register,
            state,
            item.line,
            isFromReserve,
            startPlacement,
            targetPlacement,
            lifted,
            displaced,
            relocations,
            out float maxUpperRemaining,
            out float omittedOriginDelay
        );
        if (!plan.IsValid)
        {
            return false;
        }

        state.Scanned[item.line] = targetPlacement;
        ApplyDisplacements(register, state, displaced, relocations, origin);
        totalDuration = StartUnderpassTracks(
            register,
            item,
            geometry,
            state,
            startPlacement,
            targetPlacement,
            lifted,
            plan,
            Mathf.Max(
                maxUpperRemaining > 0f ? maxUpperRemaining + ConflictPaddingSeconds : 0f,
                omittedOriginDelay
            ),
            isFromReserve
        );
        return true;
    }

    private static float StartUnderpassTracks(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        CounterPlacement startPlacement,
        CounterPlacement targetPlacement,
        IReadOnlyList<CounterPlacement> lifted,
        CounterUnderpassPlan plan,
        float earliestStart,
        bool isFromReserve
    )
    {
        CounterBox3D underpassSwept = CounterFlightPlanner.ComputeUnderpassSweptBox(
            plan,
            out CounterBox3D incomingSwept
        );
        float conflictDelay = ComputeConflictDelay(
            state,
            item.line,
            underpassSwept,
            state.LiftedLinesScratch
        );
        float startDelay = Mathf.Max(conflictDelay, earliestStart);
        WriteRestPose(state, item, geometry.WorldPose(register, targetPlacement));
        StartUpperUnderpassTracks(register, state, lifted, plan, startDelay);
        CancelTrackedMotion(item.gameObject, state);
        CounterUnderpassMove incomingMove = CounterUnderpassMove.StartIncoming(
            item.gameObject,
            register,
            geometry,
            plan,
            (item.restPos, item.restRot),
            startDelay
        );
        state.ActiveUnderpasses.Add(incomingMove);
        bool holdsOrigin = !isFromReserve && (startDelay > 0f || plan.IsDeferredTargetReveal);
        state.ActiveMotions[item.line] = new ActiveMotion(
            item,
            incomingSwept,
            startPlacement,
            targetPlacement,
            originOccupiedWhileDelayed: holdsOrigin
        );
        return startDelay + plan.TotalDuration;
    }

    private static CounterUnderpassPlan BuildValidatedUnderpassPlan(
        Register register,
        RegisterState state,
        int scannedLine,
        bool isFromReserve,
        CounterPlacement startPlacement,
        CounterPlacement targetPlacement,
        IReadOnlyList<CounterPlacement> lifted,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> relocations,
        out float maxUpperRemaining,
        out float omittedOriginDelay
    )
    {
        omittedOriginDelay = 0f;
        maxUpperRemaining = CollectLiftedBeforePlacements(
            register,
            state,
            lifted,
            state.LiftedLinesScratch,
            state.LiftedBeforeScratch
        );
        CounterUnderpassPlan immediate = PlanUnderpassForMode(
            register,
            state,
            scannedLine,
            isFromReserve,
            startPlacement,
            targetPlacement,
            lifted,
            displaced,
            relocations,
            includeDelayedOrigins: true
        );
        if (immediate.IsValid)
        {
            return immediate;
        }

        float pendingOriginClearDelay = ComputeOmittedDelayedOriginDelay(
            state,
            scannedLine,
            state.LiftedLinesScratch
        );
        if (pendingOriginClearDelay <= 0f)
        {
            return immediate;
        }

        CounterUnderpassPlan postDelay = PlanUnderpassForMode(
            register,
            state,
            scannedLine,
            isFromReserve,
            startPlacement,
            targetPlacement,
            lifted,
            displaced,
            relocations,
            includeDelayedOrigins: false
        );
        if (postDelay.IsValid)
        {
            omittedOriginDelay = pendingOriginClearDelay;
        }

        return postDelay;
    }

    private static CounterUnderpassPlan PlanUnderpassForMode(
        Register register,
        RegisterState state,
        int scannedLine,
        bool isFromReserve,
        CounterPlacement startPlacement,
        CounterPlacement targetPlacement,
        IReadOnlyList<CounterPlacement> lifted,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> relocations,
        bool includeDelayedOrigins
    )
    {
        List<CounterPlacement> staticObstacles = CollectObstacles(
            register,
            state,
            scannedLine,
            state.LiftedLinesScratch,
            includeDelayedOrigins
        );
        staticObstacles.RemoveAll(slot => displaced.Contains(slot.LineIndex));
        staticObstacles.AddRange(relocations);
        if (
            !isFromReserve
            && CounterFlightPlanner.PlanUnderpass(
                startPlacement,
                targetPlacement,
                state.LiftedBeforeScratch,
                lifted,
                staticObstacles,
                state.Surface
            )
                is { IsValid: true } direct
        )
        {
            return direct;
        }

        return CounterFlightPlanner.PlanStagedUnderpass(
            targetPlacement,
            state.LiftedBeforeScratch,
            lifted,
            staticObstacles,
            state.Surface
        );
    }

    private static float CollectLiftedBeforePlacements(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> lifted,
        HashSet<int> liftedLines,
        List<CounterPlacement> liftedBefore
    )
    {
        liftedLines.Clear();
        liftedBefore.Clear();
        float maxUpperRemaining = 0f;
        for (int i = 0; i < lifted.Count; i++)
        {
            CounterPlacement after = lifted[i];
            liftedLines.Add(after.LineIndex);
            liftedBefore.Add(
                ResolveUpperBeforePlacement(register, state, after, out float upperRem)
            );
            if (upperRem > maxUpperRemaining)
            {
                maxUpperRemaining = upperRem;
            }
        }

        return maxUpperRemaining;
    }

    private static float ComputeOmittedDelayedOriginDelay(
        RegisterState state,
        int scannedLine,
        HashSet<int>? excludedLines
    )
    {
        PruneFinishedMotions(state);
        float delay = 0f;
        foreach (KeyValuePair<int, ActiveMotion> pair in state.ActiveMotions)
        {
            int line = pair.Key;
            ActiveMotion active = pair.Value;
            if (
                !active.OriginOccupiedWhileDelayed
                || line == scannedLine
                || (excludedLines is not null && excludedLines.Contains(line))
                || !state.Scanned.ContainsKey(line)
            )
            {
                continue;
            }

            float rem = GetRemainingMotionTime(active.Item.gameObject);
            if (rem > 0.0001f)
            {
                delay = Mathf.Max(delay, rem + ConflictPaddingSeconds);
            }
        }

        return delay;
    }

    private static CounterPlacement ResolveUpperBeforePlacement(
        Register register,
        RegisterState state,
        CounterPlacement after,
        out float remainingTime
    )
    {
        remainingTime = 0f;
        CounterPlacement committed = state.Scanned.TryGetValue(
            after.LineIndex,
            out CounterPlacement prev
        )
            ? prev
            : after;
        if (!TryGetItemByLine(register, state, after.LineIndex, out CounterItem? upperItem))
        {
            return committed;
        }

        remainingTime = GetRemainingMotionTime(upperItem!.gameObject);
        if (remainingTime > 0.0001f)
        {
            // Upper item is still finishing a prior scan/underpass; our delayed track starts
            // after it settles at its committed pose.
            return committed;
        }

        return GetGeometry(state, upperItem).CurrentPlacement(register, upperItem, committed);
    }

    private static void StartUpperUnderpassTracks(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> lifted,
        CounterUnderpassPlan plan,
        float startDelay
    )
    {
        for (int i = 0; i < lifted.Count; i++)
        {
            CounterPlacement upper = lifted[i];
            state.Scanned[upper.LineIndex] = upper;
            if (
                !TryGetItemByLine(register, state, upper.LineIndex, out CounterItem? upperItem)
                || upperItem is null
            )
            {
                continue;
            }

            CounterProductGeometry upperGeom = GetGeometry(state, upperItem);
            (Vector3 upperPos, Quaternion upperRot) = upperGeom.WorldPose(register, upper);
            WriteRestPose(state, upperItem, (upperPos, upperRot));
            bool preserveExisting =
                startDelay > 0f && GetRemainingMotionTime(upperItem.gameObject) > 0.0001f;
            if (!preserveExisting)
            {
                CancelTrackedMotion(upperItem.gameObject, state);
            }

            CounterUnderpassMove upperMove = CounterUnderpassMove.StartUpper(
                upperItem.gameObject,
                register,
                upperGeom,
                plan,
                i,
                (upperPos, upperRot),
                startDelay,
                allowPendingLegacyMove: preserveExisting
            );
            state.ActiveUnderpasses.Add(upperMove);
            bool keepOrigin = false;
            CounterPlacement trackedOrigin = plan.UpperTracks[i].Before;
            CounterBox3D trackedSwept = CounterFlightPlanner.ComputeUnderpassUpperSweptBox(
                plan.UpperTracks[i]
            );
            if (
                preserveExisting
                && state.ActiveMotions.TryGetValue(upper.LineIndex, out ActiveMotion prevMotion)
            )
            {
                trackedSwept = UnionBox(prevMotion.SweptEnvelope, trackedSwept);
                if (prevMotion.OriginOccupiedWhileDelayed)
                {
                    keepOrigin = true;
                    trackedOrigin = prevMotion.Origin;
                }
            }

            state.ActiveMotions[upper.LineIndex] = new ActiveMotion(
                upperItem,
                trackedSwept,
                trackedOrigin,
                upper,
                originOccupiedWhileDelayed: keepOrigin
            );
        }
    }

    private static float? TryLaunchVerticalReveal(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        CounterPlacement target,
        float baseDelay,
        CounterPlacement? originIfVisible = null,
        CounterPlacement? otherOrigin = null
    )
    {
        // The reveal may start after a conflicting motion has vacated the column.
        // Validate its height against the settled destinations and account for the transit below.
        List<CounterPlacement> obstacles = CollectObstacles(
            register,
            state,
            item.line,
            excludedLines: null,
            includeDelayedOrigins: false,
            useMotionTargets: true
        );
        if (otherOrigin is { } occupied)
        {
            obstacles.Add(occupied);
        }

        if (
            !CounterFlightPlanner.TryComputeVerticalRevealHeight(
                target,
                RevealHeightMeters,
                obstacles,
                state.Surface,
                out float revealHeight
            )
        )
        {
            return null;
        }
        CounterBox3D revealBox = RevealEnvelope(
            CounterFlightPlanner.RestingBox(target),
            revealHeight
        );
        float startDelay = Mathf.Max(baseDelay, ComputeConflictDelay(state, item.line, revealBox));
        StartTrackedVerticalReveal(
            register,
            item,
            geometry,
            state,
            target,
            revealHeight,
            revealBox,
            startDelay,
            originIfVisible
        );
        return startDelay + RevealDurationSeconds;
    }

    private static void StartTrackedVerticalReveal(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        CounterPlacement target,
        float revealHeight,
        CounterBox3D revealBox,
        float startDelay,
        CounterPlacement? originIfVisible
    )
    {
        (Vector3 finalPos, Quaternion finalRot) = geometry.WorldPose(register, target);
        WriteRestPose(state, item, (finalPos, finalRot));
        Vector3 startPos = finalPos + Vector3.up * revealHeight;
        bool vacatesBeforeDelay =
            originIfVisible is { } visible
            && startDelay > 0f
            && MustVacateBeforeRetargeting(state, visible);
        CancelTrackedMotion(item.gameObject, state);
        if (vacatesBeforeDelay)
        {
            // Earlier scans already rely on this footprint clearing. Stage off the counter
            // while the new destination is busy so changing tracks cannot break that promise.
            item.transform.SetPositionAndRotation(ReservePosition(register, item), finalRot);
        }

        CounterUnderpassMove revealMove = CounterUnderpassMove.StartVerticalReveal(
            item.gameObject,
            register,
            startPos,
            (finalPos, finalRot),
            RevealDurationSeconds,
            startDelay
        );
        state.ActiveUnderpasses.Add(revealMove);
        bool keepsOriginWhileDelayed =
            startDelay > 0f && originIfVisible.HasValue && !vacatesBeforeDelay;
        // A reveal is vertical at its destination. A held origin is tracked separately
        // so it cannot turn the empty space between the two columns into a swept path.
        state.ActiveMotions[item.line] = new ActiveMotion(
            item,
            revealBox,
            originIfVisible ?? target,
            target,
            originOccupiedWhileDelayed: keepsOriginWhileDelayed
        );
    }

    private static CounterBox3D RevealEnvelope(CounterBox3D box, float height) =>
        new(box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinUp, box.MaxUp + height);

    private static void StowOverflowItem(CounterItem item, RegisterState state)
    {
        state.Scanned.Remove(item.line);
        state.ScannedAtCounter.Remove(item.line);
        state.BagOverflow.Add(item.line);
        state.ActiveMotions.Remove(item.line);
        CancelTrackedMotion(item.gameObject, state);
        CounterMove.Stop(item.gameObject);
        item.transform.SetPositionAndRotation(item.restPos, item.restRot);
        item.gameObject.SetActive(false);
    }

    private static void LaunchScanFlight(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        CounterFlightPlan flight
    )
    {
        CancelTrackedUnderpass(item.gameObject, state);
        var origin = ActualPose(item.transform);
        if (flight.SecondLeg is { } second)
        {
            CounterMovePath path = CounterMovePath.Go(
                item.gameObject,
                geometry.WorldPose(register, flight.FirstLeg.To),
                (flight.FirstLeg.Duration, flight.FirstLeg.Delay, flight.FirstLeg.Lift),
                (item.restPos, item.restRot),
                (second.Duration, second.Lift)
            );
            state.ActivePaths.Add(path);
            TrackMotion(state, item, path.FirstMove, origin);
            return;
        }

        CancelTrackedPath(item.gameObject, state);
        CounterMove? move = CounterMove.Go(
            item.gameObject,
            item.restPos,
            item.restRot,
            flight.FirstLeg.Duration,
            flight.FirstLeg.Delay,
            flight.FirstLeg.Lift
        );
        TrackMotion(state, item, move, origin);
    }

    private static CounterFlightPlan ShiftFlightDelay(CounterFlightPlan plan, float extraDelay)
    {
        CounterFlightLeg first = new(
            plan.FirstLeg.From,
            plan.FirstLeg.To,
            plan.FirstLeg.Duration,
            plan.FirstLeg.Delay + extraDelay,
            plan.FirstLeg.Lift
        );
        CounterFlightLeg? second = plan.SecondLeg is { } leg
            ? new CounterFlightLeg(leg.From, leg.To, leg.Duration, leg.Delay + extraDelay, leg.Lift)
            : null;
        return new CounterFlightPlan(first, second, plan.ReflowDelay + extraDelay, plan.IsValid);
    }

    private static HashSet<int> CollectTargetOverlappingUnscanned(
        RegisterState state,
        CounterPlacement target
    )
    {
        HashSet<int> excluded = state.DisplacedLinesScratch;
        excluded.Clear();
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Unscanned)
        {
            if (PlacementsCollide(pair.Value, target))
            {
                excluded.Add(pair.Key);
            }
        }

        return excluded;
    }

    private static bool MustVacateBeforeRetargeting(RegisterState state, CounterPlacement current)
    {
        if (
            !state.ActiveMotions.TryGetValue(current.LineIndex, out ActiveMotion existing)
            || GetRemainingMotionTime(existing.Item.gameObject) <= 0.0001f
        )
        {
            return false;
        }

        CounterBox3D currentBox = CounterFlightPlanner.RestingBox(current);
        CounterBox3D? heldOrigin = existing.OriginOccupiedWhileDelayed
            ? CounterFlightPlanner.RestingBox(existing.Origin)
            : null;

        foreach (var entry in state.ActiveMotions)
        {
            CounterBox3D peerSweep = entry.Value.SweptEnvelope;
            if (
                entry.Key != current.LineIndex
                && (currentBox.Intersects(peerSweep) || heldOrigin?.Intersects(peerSweep) == true)
                && GetRemainingMotionTime(entry.Value.Item.gameObject) > 0.0001f
            )
            {
                return true;
            }
        }

        return false;
    }

    private static float ComputeConflictDelay(
        RegisterState state,
        int movingLine,
        CounterBox3D sweptEnvelope,
        HashSet<int>? excludedLines = null
    )
    {
        PruneFinishedMotions(state);
        CounterBox3D padded = InflateBox(sweptEnvelope, lateral: 0.006f, vertical: 0.002f);
        float delay = 0f;
        foreach (KeyValuePair<int, ActiveMotion> pair in state.ActiveMotions)
        {
            int line = pair.Key;
            if (line == movingLine || (excludedLines is not null && excludedLines.Contains(line)))
            {
                continue;
            }

            ActiveMotion active = pair.Value;
            bool intersects =
                padded.Intersects(active.SweptEnvelope, 0.0001f)
                || (
                    active.OriginOccupiedWhileDelayed
                    && padded.Intersects(CounterFlightPlanner.RestingBox(active.Origin), 0.0001f)
                );
            if (!intersects)
            {
                continue;
            }

            float rem = GetRemainingMotionTime(active.Item.gameObject);
            if (rem > 0.0001f)
            {
                delay = Mathf.Max(delay, rem + ConflictPaddingSeconds);
            }
        }

        return delay;
    }

    private static void PruneFinishedMotions(RegisterState state)
    {
        List<int> stale = state.PruneKeysScratch;
        stale.Clear();
        foreach (KeyValuePair<int, ActiveMotion> pair in state.ActiveMotions)
        {
            CounterItem item = pair.Value.Item;
            if (
                item == null
                || item.gameObject == null
                || GetRemainingMotionTime(item.gameObject) <= 0.0001f
            )
            {
                stale.Add(pair.Key);
            }
        }

        for (int i = 0; i < stale.Count; i++)
        {
            state.ActiveMotions.Remove(stale[i]);
        }
    }

    private static float GetRemainingMotionTime(GameObject? go)
    {
        if (go == null)
        {
            return 0f;
        }

        float remaining = CounterUnderpassMove.GetRemainingTime(go);
        if (go.TryGetComponent(out CounterMove move) && move.enabled)
        {
            float moveRem =
                Mathf.Max(0f, move.delay) + Mathf.Max(0f, 1f - Mathf.Clamp01(move.t)) * move.dur;
            if (go.TryGetComponent(out CounterMovePath path) && path.enabled)
            {
                moveRem += path.SecondDuration;
            }

            if (moveRem > remaining)
            {
                remaining = moveRem;
            }
        }

        return remaining;
    }

    private static void AddDelayedOriginObstacles(
        RegisterState state,
        int scannedLine,
        HashSet<int>? excludedLines,
        List<CounterPlacement> target
    )
    {
        PruneFinishedMotions(state);
        foreach (KeyValuePair<int, ActiveMotion> pair in state.ActiveMotions)
        {
            int line = pair.Key;
            ActiveMotion active = pair.Value;
            if (
                active.OriginOccupiedWhileDelayed
                && line != scannedLine
                && (excludedLines is null || !excludedLines.Contains(line))
                && state.Scanned.ContainsKey(line)
            )
            {
                target.Add(active.Origin);
            }
        }
    }

    private static bool IsItemBelowTable(Register register, CounterItem item) =>
        item.transform.position.y < register.TopY - ReserveHeightThresholdMeters
        || item.restPos.y < register.TopY - 1f;

    private static bool PlacementsCollide(CounterPlacement a, CounterPlacement b) =>
        (a.Upright || b.Upright || (a.TopUp > b.BaseUp && b.TopUp > a.BaseUp))
        && a.Footprint.Intersects(b.Footprint, CounterZoneBounds.GapMeters);

    private static CounterBox3D InflateBox(CounterBox3D box, float lateral, float vertical) =>
        new(
            box.MinX - lateral,
            box.MaxX + lateral,
            box.MinY - lateral,
            box.MaxY + lateral,
            box.MinUp - vertical,
            box.MaxUp + vertical
        );

    private static CounterBox3D UnionBox(CounterBox3D a, CounterBox3D b) =>
        new(
            Mathf.Min(a.MinX, b.MinX),
            Mathf.Max(a.MaxX, b.MaxX),
            Mathf.Min(a.MinY, b.MinY),
            Mathf.Max(a.MaxY, b.MaxY),
            Mathf.Min(a.MinUp, b.MinUp),
            Mathf.Max(a.MaxUp, b.MaxUp)
        );
}
