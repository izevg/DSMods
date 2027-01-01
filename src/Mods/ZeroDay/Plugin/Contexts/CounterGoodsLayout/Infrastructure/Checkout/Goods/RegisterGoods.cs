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
            if (state.Session is not null && !CheckBasketStillOwned(register, state))
            {
                Clear(register);
                return;
            }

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
            if (
                !States.TryGetValue(register, out RegisterState current)
                || !ReferenceEquals(state, current)
            )
            {
                return;
            }
            if (NeedsUnscannedReflow(register, state, placedScanned))
            {
                ReflowUnscannedIncremental(register, state, reflowDelay);
            }

            SettleCounterStacks(register, state, reflowDelay);
        }
    }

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
        placedScanned = null;
        CounterProductGeometry geometry = GetGeometry(state, item);
        bool isFromReserve = !hasStart || IsItemBelowTable(register, item);
        List<CounterPlacement> externalUnscanned = CollectCounterOccupants(state);
        BaggingPackerSnapshot snapshot = state.Packer.CaptureSnapshot();
        if (
            !state.Packer.TryPlace(
                geometry.Spec,
                out CounterPlacement placement,
                out IReadOnlyList<CounterPlacement> lifted,
                pendingLargeFlats,
                externalUnscanned
            )
        )
        {
            StowOverflowItem(item, state);
            return 0f;
        }

        if (!TryRetainLayout(register, state, placement, lifted, snapshot))
        {
            return KeepScanAtCounter(
                register,
                item,
                state,
                hasStart ? plannedStart : null,
                out placedScanned
            );
        }

        if (lifted.Count > 0)
        {
            return ResolveUnderpassOrFallback(
                register,
                item,
                geometry,
                state,
                snapshot,
                isFromReserve,
                plannedStart,
                placement,
                lifted,
                pendingLargeFlats,
                externalUnscanned,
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
            placement,
            snapshot,
            out placedScanned
        );
    }

    private static List<CounterPlacement> CollectCounterOccupants(RegisterState state)
    {
        List<CounterPlacement> occupants = CollectUnscannedValues(state);
        occupants.AddRange(state.ScannedAtCounter.Values);
        return occupants;
    }

    private static bool TryRetainLayout(
        Register register,
        RegisterState state,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted,
        BaggingPackerSnapshot snapshot
    )
    {
        if (CanKeepUnscannedVisible(register, state, placement, lifted))
        {
            return true;
        }

        state.Packer.RestoreSnapshot(snapshot);
        return false;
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

        List<CounterPlacement> destinations = ScanDestinations(state, placement, lifted);
        if (CanFitIncrementalReflow(register, state, destinations))
        {
            return true;
        }

        var specs = new List<CounterItemSpec>(state.Unscanned.Count);
        foreach (int line in state.Unscanned.Keys)
        {
            specs.Add(state.GeometryByLine[line].Spec);
        }

        return CounterLayoutPlanner.PlanUnscanned(specs, state.Surface, destinations).Count
            == specs.Count;
    }

    private static bool CanRevealFromReserve(
        RegisterState state,
        CounterPlacement placement,
        IReadOnlyList<CounterPlacement> lifted,
        List<CounterItemSpec> reserved
    )
    {
        List<CounterPlacement> destinations = ScanDestinations(state, placement, lifted);
        var candidate = new CounterItemSpec[1];
        foreach (CounterItemSpec item in reserved)
        {
            candidate[0] = item;
            if (
                CounterLayoutPlanner
                    .PlanIncrementalUnscanned([], [], candidate, state.Surface, destinations)
                    .Count == 0
            )
            {
                return false;
            }
        }

        return true;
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

    private static float FinalizeNonUnderpassScan(
        Register register,
        CounterItem item,
        CounterProductGeometry geometry,
        RegisterState state,
        bool isFromReserve,
        CounterPlacement plannedStart,
        CounterPlacement placement,
        BaggingPackerSnapshot snapshot,
        out CounterPlacement? placedScanned
    )
    {
        CounterPlacement? origin = isFromReserve
            ? null
            : geometry.CurrentPlacement(register, item, plannedStart);
        if (
            HasLayoutMotion(state, item)
            && geometry.WorldPose(register, placement) == (item.restPos, item.restRot)
        )
        {
            state.Scanned[item.line] = placement;
            placedScanned = placement;
            return GetRemainingMotionTime(item.gameObject);
        }

        HashSet<int> displaced = CollectTargetOverlappingUnscanned(state, placement);
        var relocations = PlanDisplacements(register, state, displaced, origin, placement, []);
        if (
            (displaced.Count > 0 || isFromReserve)
            && !CanRevealAfterDisplacement(state, placement, displaced, relocations)
        )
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

        state.Scanned[item.line] = placement;
        ApplyDisplacements(register, state, displaced, relocations, origin);

        placedScanned = placement;
        float? duration = origin is { } start
            ? LaunchStandardScanMove(register, item, geometry, state, start, placement)
            : TryLaunchVerticalReveal(register, item, geometry, state, placement, baseDelay: 0f);
        if (duration is null)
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

        return duration.Value;
    }

    private static bool CanRevealAfterDisplacement(
        RegisterState state,
        CounterPlacement target,
        HashSet<int> displaced,
        IReadOnlyList<CounterPlacement> relocations
    )
    {
        List<CounterPlacement> obstacles = CollectScannedValues(state);
        obstacles.AddRange(relocations);
        obstacles.AddRange(
            state.Unscanned.Values.Where(slot => !displaced.Contains(slot.LineIndex))
        );
        return CounterFlightPlanner.TryComputeVerticalRevealHeight(
            target,
            RevealHeightMeters,
            obstacles,
            state.Surface,
            out _
        );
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

    private static List<CounterPlacement> CollectObstacles(
        Register register,
        RegisterState state,
        int scannedLine,
        HashSet<int>? excludedLines,
        bool includeDelayedOrigins = true,
        bool useMotionTargets = false
    )
    {
        List<CounterPlacement> result = state.ObstaclesScratch;
        result.Clear();
        CheckoutSession? session = register.Session;
        if (session is null || (state.Unscanned.Count == 0 && state.Scanned.Count == 0))
        {
            return result;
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

        return result;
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

    private static List<CounterPlacement> CollectUnscannedValues(RegisterState state)
    {
        PruneFinishedMotions(state);
        List<CounterPlacement> list = state.UnscannedScratch;
        list.Clear();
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

        return list;
    }

    private static List<CounterPlacement> CollectScannedValues(RegisterState state)
    {
        List<CounterPlacement> list = state.ScannedScratch;
        list.Clear();
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Scanned)
        {
            list.Add(pair.Value);
        }

        return list;
    }

    private static bool FitsByItself(CounterItemSpec spec, CounterZoneBounds zone)
    {
        float availableWidth = zone.MaxX - zone.MinX;
        float availableDepth = zone.MaxY - zone.MinY;
        return (spec.Width < availableWidth && spec.Depth < availableDepth)
            || (spec.Depth < availableWidth && spec.Width < availableDepth);
    }
}
