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
    private const int ScanBudgetLimit = 16384;

    private const int ReflowBudgetReserve = 6144;

    internal static void Begin(Register? register)
    {
        if (register?.Session is null || register.items.Count == 0)
        {
            return;
        }

        Clear(register);
        if (CounterSceneReader.Read(register) is not { } surface)
        {
            return;
        }

        var state = new RegisterState(new BaggingZonePacker(surface))
        {
            Session = register.Session,
        };
        if (!IndexBasketItems(register, state))
        {
            return;
        }

        States.Add(register, state);
        bool arranged = false;
        try
        {
            arranged = ArrangeInitial(register, state);
        }
        finally
        {
            if (!arranged)
            {
                Clear(register);
            }
        }
    }

    internal static void StopAtScan(GameObject gameObject, Register register, CounterItem item)
    {
        if (HasLayoutMotion(register, item))
        {
            return;
        }

        ReleaseScannedMotion(register, item);
        CounterMove.Stop(gameObject);
    }

    internal static void Scan(Register? register, CounterItem? item)
    {
        if (
            register?.Session is not null
            && item != null
            && item.product != null
            && States.TryGetValue(register, out RegisterState state)
        )
        {
            if (state.Session is not null && !ValidateScan(register, state, item))
            {
                Clear(register);
                return;
            }

            CounterScanBudget? previousBudget = state.ScanBudget;
            ScanReflowPlan? previousPlan = state.PreparedScan;
            var scanBudget = new CounterScanBudget(ScanBudgetLimit);
            scanBudget.HoldReserve(ReflowBudgetReserve);
            state.ScanBudget = scanBudget;
            state.PreparedScan = null;
            state.ScanRevision++;
            try
            {
                RunScan(register, item, state);
            }
            finally
            {
                state.LastScanEvaluations = scanBudget.Evaluations;
                state.ScanBudget = previousBudget;
                state.PreparedScan = previousPlan;
            }
        }
    }

    private static void RunScan(Register register, CounterItem item, RegisterState state)
    {
        int pendingLargeFlats = CountPendingLargeFlats(register);
        bool hasStart = state.Unscanned.Remove(item.line, out CounterPlacement plannedStart);
        float reflowDelay = MoveScanned(
            register,
            item,
            state,
            pendingLargeFlats,
            hasStart,
            plannedStart,
            out CounterPlacement? placedScanned
        );
        if (!IsStateOwned(register, state))
        {
            return;
        }

        state.ScanBudget?.ReleaseReserve();
        if (NeedsUnscannedReflow(register, state, placedScanned))
        {
            ReflowUnscannedIncremental(register, state, reflowDelay);
        }

        if (!IsStateOwned(register, state))
        {
            return;
        }

        SettleCounterStacks(register, state, reflowDelay);
    }

    private sealed record ScanPlan(
        BaggingPackerSnapshot Before,
        BaggingPackerSnapshot Packed,
        CounterPlacement? StartingSlot,
        CounterPlacement? Origin,
        CounterPlacement Target,
        IReadOnlyList<CounterPlacement> Lifted,
        RevealClearance? Reveal = null
    );

    private static float MoveScanned(
        Register register,
        CounterItem item,
        RegisterState state,
        int pendingLargeFlats,
        bool hasStart,
        CounterPlacement plannedStart,
        out CounterPlacement? placedScanned
    )
    {
        CounterProductGeometry geometry = GetGeometry(state, item);
        CounterPlacement? startingSlot =
            hasStart && !IsItemBelowTable(register, item) ? plannedStart : null;
        using var occupantsLease = CollectCounterOccupants(state);
        List<CounterPlacement> occupants = occupantsLease.Value;
        BaggingPackerSnapshot before = state.Packer.CaptureSnapshot();
        state.ScanPacker.RestoreSnapshot(before);
        if (
            !state.ScanPacker.TryPlace(
                geometry.Spec,
                out var target,
                out var lifted,
                pendingLargeFlats,
                occupants,
                state.ScanBudget
            )
        )
        {
            return HandleUnavailableScan(register, item, state, startingSlot, out placedScanned);
        }

        if (!CanKeepUnscannedVisible(register, state, target, lifted))
        {
            return KeepScanAtCounter(register, item, state, startingSlot, out placedScanned);
        }

        var plan = new ScanPlan(
            before,
            state.ScanPacker.CaptureSnapshot(),
            startingSlot,
            startingSlot is { } start ? geometry.CurrentPlacement(register, item, start) : null,
            target,
            lifted
        );
        if (lifted.Count > 0)
        {
            return ResolveUnderpassOrFallback(
                register,
                item,
                geometry,
                state,
                plan,
                pendingLargeFlats,
                occupants,
                out placedScanned
            );
        }

        return FinalizeNonUnderpassScan(register, item, geometry, state, plan, out placedScanned);
    }

    private static float HandleUnavailableScan(
        Register register,
        CounterItem item,
        RegisterState state,
        CounterPlacement? startingSlot,
        out CounterPlacement? placedScanned
    )
    {
        if (state.ScanBudget?.Exhausted == true)
        {
            return KeepScanAtCounter(register, item, state, startingSlot, out placedScanned);
        }

        StowOverflowItem(item, state);
        placedScanned = null;
        return 0f;
    }

    private static ListLease<CounterPlacement> CollectCounterOccupants(RegisterState state)
    {
        ListLease<CounterPlacement> lease = CollectUnscannedValues(state);
        lease.Value.AddRange(state.ScannedAtCounter.Values);
        return lease;
    }

    private static bool CanKeepUnscannedVisible(
        Register register,
        RegisterState state,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted
    )
    {
        if (
            state.ScannedAtCounter.Values.Any(slot =>
                PlacementsCollide(slot, placement)
                || lifted.Any(other => PlacementsCollide(slot, other))
            )
        )
        {
            return false;
        }

        List<CounterItemSpec> reserved = CollectReserveSpecs(state);
        if (reserved.Count > 0 && !CanRevealFromReserve(state, placement, lifted, reserved))
        {
            return false;
        }

        bool needsReflow = NeedsUnscannedReflow(register, state, placement);
        if (
            !needsReflow
            && !state.Unscanned.Values.Any(slot =>
                lifted.Any(other => PlacementsCollide(slot, other))
            )
        )
        {
            return true;
        }

        List<CounterPlacement> destinations = ReflowDestinations(state, placement, lifted);
        if (
            CanFitIncrementalReflow(
                register,
                state,
                destinations,
                out bool visibleFit,
                out ScanReflowPlan? prepared
            ) || visibleFit
        )
        {
            state.PreparedScan = prepared;
            return true;
        }

        return TryPrepareFullReflow(state, destinations, prepared);
    }

    private static bool TryPrepareFullReflow(
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        ScanReflowPlan? incremental
    )
    {
        var specs = new List<CounterItemSpec>(state.Unscanned.Count);
        foreach (int line in state.Unscanned.Keys)
        {
            specs.Add(state.GeometryByLine[line].Spec);
        }

        IReadOnlyList<CounterPlacement> full = CounterLayoutPlanner.PlanUnscanned(
            specs,
            state.Surface,
            out _,
            destinations,
            preferGoodsSide: true,
            state.ScanBudget
        );
        if (full.Count != specs.Count)
        {
            return false;
        }

        if (incremental is not null)
        {
            state.PreparedScan = incremental with
            {
                Full = new FullReflowPlan(specs.ToArray(), full),
            };
        }

        return true;
    }

    private static bool CanRevealFromReserve(
        RegisterState state,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted,
        List<CounterItemSpec> reserved
    )
    {
        List<CounterPlacement> destinations = ScanDestinations(state, placement, lifted);
        return CounterLayoutPlanner.CanRevealIndividually(
            reserved,
            state.Surface,
            destinations,
            state.ScanBudget
        );
    }

    private static List<CounterItemSpec> CollectReserveSpecs(RegisterState state)
    {
        var reserved = new List<CounterItemSpec>();
        if (state.Session is { } session)
        {
            foreach (var entry in state.GeometryByLine)
            {
                if (!session.Lines[entry.Key].scanned && !state.Unscanned.ContainsKey(entry.Key))
                {
                    reserved.Add(entry.Value.Spec);
                }
            }
        }

        return reserved;
    }

    private static List<CounterPlacement> ReflowDestinations(
        RegisterState state,
        CounterPlacement incoming,
        IReadOnlyList<CounterPlacement> lifted
    )
    {
        var destinations = new List<CounterPlacement>(state.Scanned.Count + 1);
        foreach (CounterPlacement current in state.Scanned.Values)
        {
            CounterPlacement replacement = current;
            foreach (CounterPlacement lift in lifted)
            {
                if (lift.LineIndex == current.LineIndex)
                {
                    replacement = lift;
                    break;
                }
            }

            destinations.Add(replacement);
        }

        destinations.Add(incoming);
        return destinations;
    }

    private static List<CounterPlacement> ScanDestinations(
        RegisterState state,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted
    )
    {
        var obstacles = new List<CounterPlacement>(state.Scanned.Count + lifted.Count + 1)
        {
            placement,
        };
        obstacles.AddRange(lifted);
        foreach (CounterPlacement scanned in state.Scanned.Values)
        {
            if (!lifted.Any(other => other.LineIndex == scanned.LineIndex))
            {
                obstacles.Add(scanned);
            }
        }

        return obstacles;
    }

    private static float KeepScanAtCounter(
        Register register,
        CounterItem item,
        RegisterState state,
        CounterPlacement? onCounter,
        out CounterPlacement? placed
    )
    {
        placed = null;
        if (state.ScanBudget?.Exhausted == true)
        {
            if (onCounter is { } safe && TryKeepCurrentScan(register, item, state, safe))
            {
                placed = safe;
            }
            else if (onCounter is null && IsItemBelowTable(register, item))
            {
                StowOverflowItem(item, state);
            }
            else
            {
                Clear(register);
            }

            return 0f;
        }

        if (onCounter is not { } start || CollectReserveSpecs(state).Count > 0)
        {
            StowOverflowItem(item, state);
            return 0f;
        }

        state.ScannedAtCounter[item.line] = start;
        state.Scanned[item.line] = start;
        placed = start;
        if (HasLayoutMotion(state, item))
        {
            return GetRemainingMotionTime(item.gameObject);
        }

        CounterProductGeometry geometry = GetGeometry(state, item);
        var rest = geometry.WorldPose(register, start);
        if (ActualPose(item.transform) != rest)
        {
            CounterPlacement current = geometry.CurrentPlacement(register, item, start);
            if (
                LaunchStandardScanMove(register, item, geometry, state, current, start) is
                { } settle
            )
            {
                return settle;
            }

            StowOverflowItem(item, state);
            placed = null;
            return 0f;
        }

        CancelMotionPreservingPose(item.gameObject, state);
        WriteRestPose(state, item, rest);
        return 0f;
    }

    private static bool TryKeepCurrentScan(
        Register register,
        CounterItem item,
        RegisterState state,
        CounterPlacement slot
    )
    {
        CounterProductGeometry geometry = GetGeometry(state, item);
        var rest = geometry.WorldPose(register, slot);
        bool ownsPathToSlot =
            HasLayoutMotion(state, item) && (item.restPos, item.restRot).Equals(rest);
        if (!ownsPathToSlot && !IsAtScanRest(item, rest))
        {
            return false;
        }

        if (!ownsPathToSlot)
        {
            CancelMotionPreservingPose(item.gameObject, state);
        }

        state.ScannedAtCounter[item.line] = slot;
        state.Scanned[item.line] = slot;
        WriteRestPose(state, item, rest);
        return true;
    }

    private static bool IsAtScanRest(CounterItem item, (Vector3 Position, Quaternion Rotation) rest)
    {
        var actual = ActualPose(item.transform);
        return (actual.Position - rest.Position).sqrMagnitude <= 0.0000000001f
            && Mathf.Abs(Quaternion.Dot(actual.Rotation, rest.Rotation)) >= 0.999999f;
    }

    private static float FinalizeNonUnderpassScan(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        ScanPlan plan,
        out CounterPlacement? placedScanned
    )
    {
        CounterPlacement placement = plan.Target;
        CounterPlacement? origin = plan.Origin;
        if (
            HasLayoutMotion(state, item)
            && geometry.WorldPose(register, placement) == (item.restPos, item.restRot)
        )
        {
            CommitPackerSnapshot(state, plan.Packed);
            state.Scanned[item.line] = placement;
            placedScanned = placement;
            return GetRemainingMotionTime(item.gameObject);
        }

        using var displacedLease = CollectTargetOverlappingUnscanned(state, placement);
        HashSet<int> displaced = displacedLease.Value;
        var relocations = PlanDisplacements(register, state, displaced, origin, placement, []);
        if (
            state.ScanBudget?.Exhausted == true
            || state.ScanBudget?.TryAdmit(2 * relocations.Count + 3) == false
        )
        {
            return KeepScanAtCounter(register, item, state, plan.StartingSlot, out placedScanned);
        }

        if (displaced.Count > 0 || origin is null)
        {
            RevealClearance? clearance = PrepareRevealAfterDisplacement(
                register,
                item,
                state,
                placement,
                displaced,
                relocations
            );
            if (clearance is null)
            {
                return KeepScanAtCounter(
                    register,
                    item,
                    state,
                    plan.StartingSlot,
                    out placedScanned
                );
            }

            plan = plan with { Reveal = clearance };
        }

        return PublishScanPlacement(
            register,
            item,
            geometry,
            state,
            plan,
            displaced,
            relocations,
            out placedScanned
        );
    }

    private static float PublishScanPlacement(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        ScanPlan plan,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> relocations,
        out CounterPlacement? placedScanned
    )
    {
        CounterPlacement placement = plan.Target;
        state.Scanned[item.line] = placement;
        int committedPackerRevision = CommitPackerSnapshot(state, plan.Packed);
        ApplyDisplacements(register, state, displaced, relocations, plan.Origin);
        if (!IsStateOwned(register, state))
        {
            placedScanned = null;
            return 0f;
        }

        float? duration = plan.Origin is { } start
            ? LaunchStandardScanMove(register, item, geometry, state, start, placement, plan.Reveal)
            : TryLaunchVerticalReveal(
                register,
                item,
                geometry,
                state,
                placement,
                baseDelay: 0f,
                prepared: plan.Reveal
            );
        if (duration is null)
        {
            if (state.PackerRevision == committedPackerRevision)
            {
                CommitPackerSnapshot(state, plan.Before);
            }

            return KeepScanAtCounter(register, item, state, plan.StartingSlot, out placedScanned);
        }

        placedScanned = placement;
        return duration.Value;
    }

    private sealed record RevealClearance(
        CounterSurface Surface,
        CounterPlacement Target,
        CounterPlacement[] Obstacles,
        float Height
    );

    private static RevealClearance? PrepareRevealAfterDisplacement(
        Register register,
        CounterItem item,
        RegisterState state,
        CounterPlacement target,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> relocations
    )
    {
        if (state.ScanBudget?.TryEvaluate() == false)
        {
            return null;
        }

        using ListLease<CounterPlacement> obstaclesLease =
            displaced.Count == 0
                ? CollectObstacles(
                    register,
                    state,
                    item.line,
                    null,
                    includeDelayedOrigins: false,
                    useMotionTargets: true
                )
                : CollectScannedValues(state);
        List<CounterPlacement> obstacles = obstaclesLease.Value;
        if (displaced.Count > 0)
        {
            obstacles.AddRange(relocations);
            obstacles.AddRange(
                state.Unscanned.Values.Where(slot => !displaced.Contains(slot.LineIndex))
            );
        }

        return CounterFlightPlanner.TryComputeVerticalRevealHeight(
            target,
            RevealHeightMeters,
            obstacles,
            state.Surface,
            out float height
        )
            ? new RevealClearance(state.Surface, target, obstacles.ToArray(), height)
            : null;
    }

    private static int CountPendingLargeFlats(Register register)
    {
        CheckoutSession? session = register.Session;
        if (session is null)
        {
            return 0;
        }

        int count = 0;
        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem candidate = register.items[i];
            if (
                candidate != null
                && candidate.product != null
                && (uint)candidate.line < (uint)session.Lines.Count
                && !session.Lines[candidate.line].scanned
                && candidate.product.Format is ProductFormat.Doujin or ProductFormat.Magazine
            )
            {
                count++;
            }
        }

        return count;
    }

    private static ListLease<CounterPlacement> CollectObstacles(
        Register register,
        RegisterState state,
        int scannedLine,
        HashSet<int>? excludedLines,
        bool includeDelayedOrigins = true,
        bool useMotionTargets = false
    )
    {
        ListLease<CounterPlacement> lease = state.RentObstacles();
        List<CounterPlacement> result = lease.Value;
        CheckoutSession? session = register.Session;
        if (session is null || (state.Unscanned.Count == 0 && state.Scanned.Count == 0))
        {
            return lease;
        }

        AddUnscannedObstacles(
            register,
            state,
            session,
            scannedLine,
            excludedLines,
            result,
            useMotionTargets
        );
        AddScannedObstacles(state, session, scannedLine, excludedLines, result);
        if (includeDelayedOrigins)
        {
            AddDelayedOriginObstacles(state, scannedLine, excludedLines, result);
        }

        return lease;
    }

    private static void AddUnscannedObstacles(
        Register register,
        RegisterState state,
        CheckoutSession session,
        int scannedLine,
        HashSet<int>? excludedLines,
        List<CounterPlacement> target,
        bool useMotionTargets
    )
    {
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Unscanned)
        {
            int line = pair.Key;
            if (
                line != scannedLine
                && (excludedLines is null || !excludedLines.Contains(line))
                && (uint)line < (uint)session.Lines.Count
                && !session.Lines[line].scanned
            )
            {
                CounterPlacement obstacle = pair.Value;
                if (
                    !(
                        useMotionTargets
                        && state.ActiveMotions.TryGetValue(line, out ActiveMotion active)
                        && active.Target == obstacle
                    ) && TryGetItemByLine(register, state, line, out CounterItem? candidate)
                )
                {
                    obstacle = GetGeometry(state, candidate!)
                        .CurrentPlacement(register, candidate!, pair.Value);
                }

                target.Add(obstacle);
            }
        }
    }

    private static void AddScannedObstacles(
        RegisterState state,
        CheckoutSession session,
        int scannedLine,
        HashSet<int>? excludedLines,
        List<CounterPlacement> target
    )
    {
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Scanned)
        {
            int line = pair.Key;
            if (
                line != scannedLine
                && (excludedLines is null || !excludedLines.Contains(line))
                && (uint)line < (uint)session.Lines.Count
                && session.Lines[line].scanned
            )
            {
                target.Add(pair.Value);
            }
        }
    }

    private static ListLease<CounterPlacement> CollectUnscannedValues(RegisterState state)
    {
        PruneFinishedMotions(state);
        ListLease<CounterPlacement> lease = state.RentUnscanned();
        List<CounterPlacement> list = lease.Value;
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Unscanned)
        {
            list.Add(pair.Value);
        }

        foreach (KeyValuePair<int, ActiveMotion> pair in state.ActiveMotions)
        {
            if (pair.Value.OriginOccupiedWhileDelayed && state.Scanned.ContainsKey(pair.Key))
            {
                list.Add(pair.Value.Origin);
            }
        }

        return lease;
    }

    private static ListLease<CounterPlacement> CollectScannedValues(RegisterState state)
    {
        ListLease<CounterPlacement> lease = state.RentScanned();
        List<CounterPlacement> list = lease.Value;
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Scanned)
        {
            list.Add(pair.Value);
        }

        return lease;
    }

    private static bool FitsByItself(CounterItemSpec spec, CounterZoneBounds zone)
    {
        float availableWidth = zone.MaxX - zone.MinX;
        float availableDepth = zone.MaxY - zone.MinY;
        return (spec.Width < availableWidth && spec.Depth < availableDepth)
            || (spec.Depth < availableWidth && spec.Width < availableDepth);
    }
}
