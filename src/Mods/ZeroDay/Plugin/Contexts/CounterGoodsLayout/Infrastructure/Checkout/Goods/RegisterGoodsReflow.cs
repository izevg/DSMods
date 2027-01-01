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
        using var itemsLease = state.RentActiveItems();
        using var specsLease = state.RentSpecs();
        if (
            !CollectUnscannedSpecs(
                register,
                state,
                dropIn: true,
                itemsLease.Value,
                specsLease.Value
            )
        )
        {
            return false;
        }

        state.Unscanned.Clear();
        List<CounterItem> items = itemsLease.Value;
        if (items.Count == 0)
        {
            return true;
        }

        IReadOnlyList<CounterPlacement> planned = CounterLayoutPlanner.PlanUnscanned(
            specsLease.Value,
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

    private static bool CollectUnscannedSpecs(
        Register register,
        RegisterState state,
        bool dropIn,
        List<CounterItem> items,
        List<CounterItemSpec> specs
    )
    {
        CheckoutSession? session = register.Session;
        if (session is null)
        {
            return false;
        }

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

        InitialDrop[] drops = PrepareInitialDrops(register, state, plan);
        var reserve = new List<CounterItem>();
        foreach (CounterItem item in items)
        {
            if (!state.Unscanned.ContainsKey(item.line))
            {
                reserve.Add(item);
            }
        }

        if (!CheckBasketStillOwned(register, state))
        {
            return false;
        }

        bool foreignMoveHooks = CounterGoodsLayoutModule.HasForeignMoveHooks();
        foreach (InitialDrop drop in drops)
        {
            RevealInitialItem(state, drop, revealHeight);
            if (!InitialPublicationStillOwned(register, state, foreignMoveHooks))
            {
                return false;
            }
        }

        foreach (CounterItem item in reserve)
        {
            HoldInReserve(register, state, item);
            if (!InitialPublicationStillOwned(register, state, foreignMoveHooks))
            {
                return false;
            }
        }

        return true;
    }

    private static InitialDrop[] PrepareInitialDrops(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> plan
    )
    {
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
        var drops = new InitialDrop[revealOrder.Count];
        for (int i = 0; i < revealOrder.Count; i++)
        {
            CounterPlacement slot = revealOrder[i];
            CounterItem item = state.ItemsByLine[slot.LineIndex];
            drops[i] = new(
                item,
                state.GeometryByLine[slot.LineIndex].WorldPose(register, slot),
                0.12f + i * stagger
            );
        }

        return drops;
    }

    private sealed record InitialDrop(
        CounterItem Item,
        (Vector3 Position, Quaternion Rotation) Pose,
        float Delay
    );

    private static bool InitialPublicationStillOwned(
        Register register,
        RegisterState state,
        bool foreignMoveHooks
    ) =>
        States.TryGetValue(register, out RegisterState current)
        && ReferenceEquals(current, state)
        && ReferenceEquals(state.Session, register.Session)
        && (!foreignMoveHooks || CheckBasketStillOwned(register, state));

    private static void RevealInitialItem(RegisterState state, InitialDrop drop, float revealHeight)
    {
        CounterItem item = drop.Item;
        (Vector3 pos, Quaternion rot) = drop.Pose;
        WriteRestPose(state, item, (pos, rot));
        item.transform.SetPositionAndRotation(pos + Vector3.up * revealHeight, rot);
        // Unity may normalize the quaternion written to the Transform.
        var origin = ActualPose(item.transform);
        CounterMove? move = CounterMove.Go(
            item.gameObject,
            pos,
            rot,
            RevealDurationSeconds,
            drop.Delay,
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
        int revision = state.ScanRevision;
        using var activeLease = state.RentActiveItems();
        using var specsLease = state.RentSpecs();
        if (!CollectUnscannedSpecs(register, state, false, activeLease.Value, specsLease.Value))
        {
            return;
        }

        bool hasReserve = state.Unscanned.Count < activeLease.Value.Count;
        using var destinationsLease = CollectScannedValues(state);
        using var pendingLease = state.RentPendingItems();
        using var keptPlacementsLease = state.RentKeptPlacements();
        using var keptSpecsLease = state.RentKeptSpecs();
        bool requiresSettling = PartitionUnscannedItems(
            register,
            state,
            activeLease.Value,
            destinationsLease.Value,
            pendingLease.Value,
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            reflowDelay,
            revision
        );
        if (
            state.ScanRevision != revision
            || !IsStateOwned(register, state)
            || pendingLease.Value.Count == 0
        )
        {
            return;
        }

        IReadOnlyList<CounterPlacement> newlyPlaced = ChooseReflowPlacements(
            state,
            activeLease.Value,
            destinationsLease.Value,
            pendingLease.Value,
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            specsLease.Value,
            hasReserve,
            requiresSettling
        );
        ApplyIncrementalReflowPlacements(
            register,
            state,
            newlyPlaced,
            pendingLease.Value,
            reflowDelay,
            revision
        );
    }

    private static IReadOnlyList<CounterPlacement> ChooseReflowPlacements(
        RegisterState state,
        List<CounterItem> activeItems,
        List<CounterPlacement> destinations,
        List<CounterItem> pendingItems,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        List<CounterItemSpec> specsScratch,
        bool hasReserve,
        bool requiresSettling
    )
    {
        CollectPendingSpecs(state, pendingItems, specsScratch);
        // A column movement makes settleDelay part of the preparation. Only reuse
        // the speculative fit if the partition kept every support at the same pose.
        ScanReflowPlan? reusable = FindReusableReflow(
            state,
            destinations,
            keptPlacements,
            keptSpecs,
            specsScratch,
            requiresSettling
        );
        bool noKeptItems = keptPlacements.Count == 0;
        if (noKeptItems && hasReserve && reusable is null && pendingItems.Count > 1)
        {
            IReadOnlyList<CounterPlacement> directFull = PlanFullReflow(
                state,
                activeItems,
                specsScratch,
                destinations,
                prepared: null
            );
            pendingItems.Clear();
            pendingItems.AddRange(activeItems);
            return directFull;
        }

        IReadOnlyList<CounterPlacement> newlyPlaced =
            reusable?.Placed
            ?? PlanPendingReflow(
                state,
                destinations,
                pendingItems,
                keptPlacements,
                keptSpecs,
                specsScratch
            );
        // A displacement can send a pending reveal back to reserve. When no stationary
        // unscanned items remain, give the full planner a chance to place all remaining lines.
        if ((!hasReserve || noKeptItems) && newlyPlaced.Count != pendingItems.Count)
        {
            IReadOnlyList<CounterPlacement> fullReflow = PlanFullReflow(
                state,
                activeItems,
                specsScratch,
                destinations,
                reusable?.Full
            );
            if (
                fullReflow.Count == activeItems.Count
                || (noKeptItems && fullReflow.Count > newlyPlaced.Count)
            )
            {
                newlyPlaced = fullReflow;
                pendingItems.Clear();
                pendingItems.AddRange(activeItems);
            }
        }

        return newlyPlaced;
    }

    private static ScanReflowPlan? FindReusableReflow(
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        List<CounterItemSpec> pendingSpecs,
        bool requiresSettling
    )
    {
        ScanReflowPlan? prepared = state.PreparedScan;
        if (
            requiresSettling
            || prepared is null
            || !CanReuseScanReflowPlan(
                prepared,
                state,
                destinations,
                keptPlacements,
                keptSpecs,
                pendingSpecs
            )
        )
        {
            return null;
        }

        return prepared;
    }

    private static IReadOnlyList<CounterPlacement> PlanFullReflow(
        RegisterState state,
        List<CounterItem> activeItems,
        List<CounterItemSpec> specsScratch,
        IReadOnlyList<CounterPlacement> destinations,
        FullReflowPlan? prepared
    )
    {
        specsScratch.Clear();
        foreach (CounterItem item in activeItems)
        {
            specsScratch.Add(state.GeometryByLine[item.line].Spec);
        }

        return prepared is not null && prepared.Specs.SequenceEqual(specsScratch)
            ? prepared.Placed
            : CounterLayoutPlanner.PlanUnscanned(
                specsScratch,
                state.Surface,
                out _,
                destinations,
                preferGoodsSide: true,
                state.ScanBudget
            );
    }

    private sealed record ScanReflowPlan(
        CounterSurface Surface,
        CounterPlacement[] Destinations,
        CounterPlacement[] Kept,
        CounterItemSpec[] KeptSpecs,
        CounterItemSpec[] Pending,
        IReadOnlyList<CounterPlacement> Placed,
        FullReflowPlan? Full = null
    );

    private sealed record FullReflowPlan(
        CounterItemSpec[] Specs,
        IReadOnlyList<CounterPlacement> Placed
    );

    private static bool CanFitIncrementalReflow(
        Register register,
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        out bool visibleFit,
        out ScanReflowPlan? prepared
    )
    {
        visibleFit = false;
        prepared = null;
        using var activeLease = state.RentActiveItems();
        using var specsLease = state.RentSpecs();
        if (!CollectUnscannedSpecs(register, state, false, activeLease.Value, specsLease.Value))
        {
            return false;
        }

        using var pendingLease = state.RentPendingItems();
        using var keptPlacementsLease = state.RentKeptPlacements();
        using var keptSpecsLease = state.RentKeptSpecs();
        bool requiresSettling = PartitionUnscannedItems(
            register,
            state,
            activeLease.Value,
            destinations,
            pendingLease.Value,
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            settleDelay: null,
            revision: state.ScanRevision
        );
        bool hasReserve = state.Unscanned.Count < activeLease.Value.Count;
        if (hasReserve && !RetainVisiblePending(state, pendingLease.Value))
        {
            visibleFit = true;
            return false;
        }

        IReadOnlyList<CounterPlacement> placements = PlanPendingReflow(
            state,
            destinations,
            pendingLease.Value,
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            specsLease.Value
        );
        if (!hasReserve && !requiresSettling && pendingLease.Value.Count > 0)
        {
            prepared = new(
                state.Surface,
                destinations.ToArray(),
                keptPlacementsLease.Value.ToArray(),
                keptSpecsLease.Value.ToArray(),
                specsLease.Value.ToArray(),
                placements
            );
        }

        visibleFit = AllUnscannedCovered(state, keptPlacementsLease.Value, placements);
        return !hasReserve && placements.Count == pendingLease.Value.Count;
    }

    private static bool RetainVisiblePending(RegisterState state, List<CounterItem> pending)
    {
        pending.RemoveAll(item => !state.Unscanned.ContainsKey(item.line));
        return pending.Count > 0;
    }

    private static bool AllUnscannedCovered(
        RegisterState state,
        List<CounterPlacement> kept,
        IReadOnlyList<CounterPlacement> placed
    )
    {
        foreach (int line in state.Unscanned.Keys)
        {
            bool found = false;
            for (int i = 0; i < kept.Count; i++)
            {
                if (kept[i].LineIndex == line)
                {
                    found = true;
                    break;
                }
            }

            for (int i = 0; !found && i < placed.Count; i++)
            {
                if (placed[i].LineIndex == line)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanReuseScanReflowPlan(
        ScanReflowPlan plan,
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        List<CounterItemSpec> pendingSpecs
    ) =>
        ReferenceEquals(plan.Surface, state.Surface)
        && plan.Destinations.SequenceEqual(destinations)
        && plan.Kept.SequenceEqual(keptPlacements)
        && plan.KeptSpecs.SequenceEqual(keptSpecs)
        && plan.Pending.SequenceEqual(pendingSpecs);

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

        using var keptPlacementsLease = state.RentKeptPlacements();
        using var keptSpecsLease = state.RentKeptSpecs();
        using var specsLease = state.RentSpecs();
        CollectDisplacedSpecs(
            register,
            state,
            displaced,
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            specsLease.Value
        );
        IReadOnlyList<CounterPlacement> placements = CounterLayoutPlanner.PlanIncrementalUnscanned(
            keptPlacementsLease.Value,
            keptSpecsLease.Value,
            specsLease.Value,
            state.Surface,
            destinations,
            preferGoodsSide: true,
            state.ScanBudget
        );
        if (placements.Count != specsLease.Value.Count && specsLease.Value.Count > 1)
        {
            destinations.AddRange(keptPlacementsLease.Value);
            placements = CounterLayoutPlanner.PlanUnscanned(
                specsLease.Value,
                state.Surface,
                out _,
                destinations,
                preferGoodsSide: true,
                state.ScanBudget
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
        int revision = state.ScanRevision;
        foreach (int line in displaced)
        {
            if (state.ScanRevision != revision || !IsStateOwned(register, state))
            {
                return;
            }

            if (!placements.Any(target => target.LineIndex == line))
            {
                // Some destinations only fit after the incoming item leaves its origin.
                // Vacate the bagging slot now and let post-scan reflow reveal these items.
                state.Unscanned.Remove(line);
                HoldInReserve(register, state, state.ItemsByLine[line]);
            }
        }

        foreach (CounterPlacement target in placements)
        {
            if (state.ScanRevision != revision || !IsStateOwned(register, state))
            {
                return;
            }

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
        HashSet<int> displaced,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        List<CounterItemSpec> specs
    )
    {
        keptPlacements.Clear();
        keptSpecs.Clear();
        specs.Clear();
        foreach (KeyValuePair<int, CounterPlacement> pair in state.Unscanned)
        {
            int line = pair.Key;
            CounterItemSpec spec = state.GeometryByLine[line].Spec;
            if (!displaced.Contains(line))
            {
                keptPlacements.Add(pair.Value);
                keptSpecs.Add(spec);
            }
            else if (!IsItemBelowTable(register, state.ItemsByLine[line]))
            {
                specs.Add(spec);
            }
        }
    }

    private static void CollectPendingSpecs(
        RegisterState state,
        List<CounterItem> pendingItems,
        List<CounterItemSpec> specs
    )
    {
        specs.Clear();
        foreach (CounterItem item in pendingItems)
        {
            specs.Add(GetGeometry(state, item).Spec);
        }
    }

    private static IReadOnlyList<CounterPlacement> PlanPendingReflow(
        RegisterState state,
        IReadOnlyList<CounterPlacement> destinations,
        List<CounterItem> pendingItems,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        List<CounterItemSpec> specs
    )
    {
        CollectPendingSpecs(state, pendingItems, specs);
        return CounterLayoutPlanner.PlanIncrementalUnscanned(
            keptPlacements,
            keptSpecs,
            specs,
            state.Surface,
            destinations,
            preferGoodsSide: true,
            state.ScanBudget
        );
    }

    private static bool PartitionUnscannedItems(
        Register register,
        RegisterState state,
        List<CounterItem> activeItems,
        IReadOnlyList<CounterPlacement> destinations,
        List<CounterItem> pendingItems,
        List<CounterPlacement> keptPlacements,
        List<CounterItemSpec> keptSpecs,
        float? settleDelay,
        int revision
    )
    {
        pendingItems.Clear();
        keptPlacements.Clear();
        keptSpecs.Clear();

        using var candidatesLease = state.RentSettleCandidates();
        List<(CounterItem Item, CounterPlacement Slot)> candidates = candidatesLease.Value;
        CollectSettleCandidates(register, state, activeItems, candidates, pendingItems);
        bool requiresSettling = false;
        foreach ((CounterItem item, CounterPlacement oldSlot) in candidates)
        {
            if (state.ScanRevision != revision || !IsStateOwned(register, state))
            {
                return requiresSettling;
            }

            CounterPlacement slot = CounterStackSettle.InColumn(
                oldSlot,
                keptPlacements,
                destinations
            );
            bool clear = IsUnscannedSlotStillClear(state.Surface, slot, destinations);
            if (clear && slot != oldSlot)
            {
                requiresSettling = true;
                if (settleDelay is { } delay)
                {
                    clear = ReflowInColumn(register, state, item, oldSlot, slot, delay);
                    if (state.ScanRevision != revision || !IsStateOwned(register, state))
                    {
                        return requiresSettling;
                    }
                }
            }

            if (!clear)
            {
                pendingItems.Add(item);
                continue;
            }

            keptPlacements.Add(slot);
            keptSpecs.Add(GetGeometry(state, item).Spec);
        }

        return requiresSettling;
    }

    private static void CollectSettleCandidates(
        Register register,
        RegisterState state,
        List<CounterItem> activeItems,
        List<(CounterItem Item, CounterPlacement Slot)> candidates,
        List<CounterItem> pendingItems
    )
    {
        foreach (CounterItem item in activeItems)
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
                pendingItems.Add(item);
            }
        }

        candidates.Sort(static (a, b) => a.Slot.BaseUp.CompareTo(b.Slot.BaseUp));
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
        List<CounterItem> pending,
        float reflowDelay,
        int revision
    )
    {
        var placedByLine = new Dictionary<int, CounterPlacement>(newlyPlaced.Count);
        for (int i = 0; i < newlyPlaced.Count; i++)
        {
            placedByLine[newlyPlaced[i].LineIndex] = newlyPlaced[i];
        }

        for (int i = 0; i < pending.Count; i++)
        {
            if (state.ScanRevision != revision || !IsStateOwned(register, state))
            {
                return;
            }

            CounterItem item = pending[i];
            if (state.Session is { } session && session.Lines[item.line].scanned)
            {
                continue;
            }

            if (!placedByLine.TryGetValue(item.line, out CounterPlacement target))
            {
                state.Unscanned.Remove(item.line);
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
            LaunchReflowRevealOrHold(
                register,
                state,
                item,
                geom,
                target,
                reflowDelay,
                origin: null,
                otherOrigin: null
            );
            return;
        }

        CounterPlacement current = geom.CurrentPlacement(register, item, target);
        CounterFlightPlan flight = PlanReflowFlight(
            register,
            state,
            item.line,
            current,
            target,
            otherOrigin
        );
        if (flight.IsValid && !MustVacateBeforeRetargeting(state, current))
        {
            CounterBox3D swept = CounterFlightPlanner.ComputePlanSweptBox(flight);
            if (ComputeConflictDelay(state, item.line, swept) <= 0.0001f)
            {
                var targetPose = geom.WorldPose(register, target);
                WriteRestPose(state, item, targetPose);
                state.ActiveMotions[item.line] = new ActiveMotion(
                    item,
                    swept,
                    current,
                    target,
                    originOccupiedWhileDelayed: false
                );
                LaunchScanFlight(register, item, geom, state, flight, targetPose);
                return;
            }
        }

        // Lateral path crosses counter equipment or an active scan flight: evacuate cleanly
        // via a checked vertical reveal directly above the new slot instead of sweeping across props.
        LaunchReflowRevealOrHold(register, state, item, geom, target, 0f, current, otherOrigin);
    }

    private static CounterFlightPlan PlanReflowFlight(
        Register register,
        RegisterState state,
        int line,
        CounterPlacement current,
        CounterPlacement target,
        CounterPlacement? otherOrigin
    )
    {
        using var obstaclesLease = CollectObstacles(register, state, line, null);
        List<CounterPlacement> obstacles = obstaclesLease.Value;
        if (otherOrigin is { } occupied)
        {
            obstacles.Add(occupied);
        }

        return CounterFlightPlanner.PlanScanFlight(
            current,
            target,
            obstacles,
            startDelay: 0f,
            inserted: false,
            surface: state.Surface
        );
    }

    private static void LaunchReflowRevealOrHold(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterProductGeometry geom,
        CounterPlacement target,
        float delay,
        CounterPlacement? origin,
        CounterPlacement? otherOrigin
    )
    {
        if (
            TryLaunchVerticalReveal(
                register,
                item,
                geom,
                state,
                target,
                delay,
                origin,
                otherOrigin,
                enforceBudget: false
            )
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
        int revision = state.ScanRevision;
        using var destinationsLease = CollectScannedValues(state);
        List<CounterPlacement> destinations = destinationsLease.Value;
        destinations.AddRange(state.Unscanned.Values);
        using var stackLease = state.RentSettleCandidates();
        List<(CounterItem Item, CounterPlacement Slot)> stack = stackLease.Value;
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
            if (state.ScanRevision != revision || !IsStateOwned(register, state))
            {
                return;
            }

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
            && TrySettleVertically(register, state, item, current, target, delay, scanned)
        )
        {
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
                    inReserve ? null : current,
                    enforceBudget: false
                )
                is null
            )
            {
                return false;
            }

            CommitColumnTarget(state, target, scanned: true);
            return true;
        }

        state.Unscanned[item.line] = target;
        LaunchReflowItem(register, state, item, geometry, target, inReserve, delay);
        return state.Unscanned.ContainsKey(item.line);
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
        float settleDelay,
        bool scanned
    )
    {
        CounterBox3D settleSwept = UnionBox(
            CounterFlightPlanner.RestingBox(oldSlot),
            CounterFlightPlanner.RestingBox(updated)
        );
        if (
            MustVacateBeforeRetargeting(state, oldSlot)
            || state.Surface.IntersectsAnyObstacle(settleSwept, lateralOverride: 0f)
            || SettleBlockedByObstacles(register, state, item.line, settleSwept)
        )
        {
            return false;
        }

        float delay = Mathf.Max(settleDelay, ComputeConflictDelay(state, item.line, settleSwept));
        var targetPose = GetGeometry(state, item).WorldPose(register, updated);
        CommitColumnTarget(state, updated, scanned);
        WriteRestPose(state, item, targetPose);
        CancelTrackedMotion(item.gameObject, state);
        var origin = ActualPose(item.transform);
        state.ActiveMotions[item.line] = new ActiveMotion(
            item,
            settleSwept,
            oldSlot,
            updated,
            originOccupiedWhileDelayed: delay > 0f
        );
        int revision = state.ScanRevision;
        CounterMove? move = CounterMove.Go(
            item.gameObject,
            targetPose.Position,
            targetPose.Rotation,
            0.16f,
            delay,
            0f
        );
        ReconcileMoveAfterGo(register, state, item, move, targetPose, origin, revision);
        return true;
    }

    private static bool SettleBlockedByObstacles(
        Register register,
        RegisterState state,
        int line,
        CounterBox3D settleSwept
    )
    {
        using var obstaclesLease = CollectObstacles(
            register,
            state,
            line,
            excludedLines: null,
            includeDelayedOrigins: false,
            useMotionTargets: true
        );
        return obstaclesLease.Value.Any(obstacle =>
            settleSwept.Intersects(CounterFlightPlanner.RestingBox(obstacle), 0.0001f)
        );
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
