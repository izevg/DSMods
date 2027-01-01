using System;
using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterFlightPlanner
{
    private const float UnderpassDescendDuration = 0.08f;

    private const float UnderpassDetourPadding = 0.012f;

    /// <summary>
    /// Plans a dedicated 3-phase synchronized underpass (lift upper group -> low horizontal slide
    /// -> settle upper group) without ever invoking the high-arc overflight solver.
    /// </summary>
    public static CounterUnderpassPlan PlanUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> liftedBefore,
        IReadOnlyList<CounterPlacement> liftedAfter,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface = null
    )
    {
        CounterUpperLiftTrack[] tracks = BuildUpperTracks(liftedBefore, liftedAfter);
        if (tracks.Length == 0 || !AreUpperTracksClear(tracks, staticObstacles, surface))
        {
            return InvalidUnderpass(start, end, tracks);
        }

        if (
            TryBuildElevatedUnderpass(
                start,
                end,
                tracks,
                staticObstacles,
                surface,
                out var elevated
            )
        )
        {
            return elevated;
        }

        if (
            start.BaseUp <= end.BaseUp + 0.0005f
            && TryBuildLevelOrAscendingUnderpass(
                start,
                end,
                tracks,
                staticObstacles,
                surface,
                out var levelOrAsc
            )
        )
        {
            return levelOrAsc;
        }

        return InvalidUnderpass(start, end, tracks);
    }

    private static bool TryBuildLevelOrAscendingUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        if (start.BaseUp < end.BaseUp - 0.0005f)
        {
            return TryBuildAscendingUnderpass(
                start,
                end,
                tracks,
                staticObstacles,
                surface,
                out plan
            );
        }

        if (
            TryPlanLowHorizontalPath(
                start.AtBase(end.BaseUp),
                end,
                UnderpassLiftDuration,
                tracks,
                staticObstacles,
                surface,
                out CounterUnderpassSegment[] segments
            )
        )
        {
            plan = new CounterUnderpassPlan(
                isValid: true,
                UnderpassLiftDuration,
                segments[^1].EndTime,
                UnderpassSettleDuration,
                segments,
                tracks
            );
            return true;
        }

        plan = default!;
        return false;
    }

    /// <summary>
    /// Plans a validated collision-free staged underpass when direct lateral entry from
    /// <c>start</c> is blocked by counter equipment or when the incoming item is staged from reserve.
    /// Returns <see cref="CounterUnderpassPlan.IsValid"/> == false if the upper lift itself is blocked.
    /// </summary>
    public static CounterUnderpassPlan PlanStagedUnderpass(
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> liftedBefore,
        IReadOnlyList<CounterPlacement> liftedAfter,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface = null
    )
    {
        CounterUpperLiftTrack[] tracks = BuildUpperTracks(liftedBefore, liftedAfter);
        if (tracks.Length == 0 || !AreUpperTracksClear(tracks, staticObstacles, surface))
        {
            return InvalidUnderpass(end, end, tracks);
        }

        if (
            TryBuildStagedApproachUnderpass(
                end,
                tracks,
                staticObstacles,
                surface,
                out CounterUnderpassPlan staged
            )
        )
        {
            return staged;
        }

        // Counter is densely packed around target: lift the upper group cleanly to Held,
        // place the incoming item cleanly underneath once Held clears target.TopUp, then settle.
        CounterBox3D targetBox = RestingBox(end);
        if (
            surface is not null
            && !surface.IsBoxSupportedAndClear(targetBox, FlightPropLateralMargin)
        )
        {
            return InvalidUnderpass(end, end, tracks);
        }

        for (int i = 0; i < staticObstacles.Count; i++)
        {
            if (targetBox.Intersects(RestingBox(staticObstacles[i])))
            {
                return InvalidUnderpass(end, end, tracks);
            }
        }

        var holdSeg = new CounterUnderpassSegment(end, end, UnderpassLiftDuration, 0.02f, 0f);
        return new CounterUnderpassPlan(
            isValid: true,
            UnderpassLiftDuration,
            holdSeg.EndTime,
            UnderpassSettleDuration,
            [holdSeg],
            tracks,
            isStagedReveal: true,
            isDeferredTargetReveal: true
        );
    }

    private static bool TryBuildElevatedUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        plan = default!;
        if (start.BaseUp <= end.BaseUp + 0.0005f)
        {
            return false;
        }

        // Subcase A: Clean vertical pre-descent right at start (in parallel with Phase 1 lift).
        if (TryBuildInPlaceDescentUnderpass(start, end, tracks, staticObstacles, surface, out plan))
        {
            return true;
        }

        // Subcase B: Support sits underneath start; slide horizontally to clear staging point, then descend.
        if (
            TryBuildApproachDescentUnderpass(start, end, tracks, staticObstacles, surface, out plan)
        )
        {
            return true;
        }

        // Subcase C: Low elevated start (e.g. stacked on an unscanned sheet) slides across at start.BaseUp
        // once upper tracks lift cleanly above start.TopUp, then descends vertically onto end.
        return TryBuildHighSlideThenDescendUnderpass(
            start,
            end,
            tracks,
            staticObstacles,
            surface,
            out plan
        );
    }

    private static bool TryBuildAscendingUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        Span<float> targetYaws = [end.YawDeg, start.YawDeg];
        for (int yi = 0; yi < targetYaws.Length; yi++)
        {
            CounterPlacement raised = WithPose(
                start,
                start.CenterX,
                start.CenterY,
                end.BaseUp,
                targetYaws[yi]
            );
            var ascend = new CounterUnderpassSegment(start, raised, 0f, UnderpassLiftDuration, 0f);
            if (
                IsSegmentClear(
                    ascend,
                    tracks,
                    UnderpassLiftDuration,
                    staticObstacles,
                    surface,
                    true
                )
                && TryPlanLowHorizontalPath(
                    raised,
                    end,
                    UnderpassLiftDuration,
                    tracks,
                    staticObstacles,
                    surface,
                    out CounterUnderpassSegment[] slideSegments
                )
            )
            {
                plan = PrependSegmentAndBuild(ascend, slideSegments, tracks);
                return true;
            }
        }

        plan = default!;
        return false;
    }

    private static bool TryBuildHighSlideThenDescendUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] baseTracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        plan = default!;
        CounterPlacement aboveEnd = WithPose(
            end,
            end.CenterX,
            end.CenterY,
            start.BaseUp,
            end.YawDeg
        );
        if (
            start.BaseUp > UnderpassMaxLowHeight
            || !TryPrepareRaisedTracks(start, baseTracks, staticObstacles, surface, out var raised)
            || !TryPlanLowHorizontalPath(
                start,
                aboveEnd,
                UnderpassLiftDuration,
                raised,
                staticObstacles,
                surface,
                out CounterUnderpassSegment[] slideSegments
            )
        )
        {
            return false;
        }

        var descend = new CounterUnderpassSegment(
            aboveEnd,
            end,
            slideSegments[^1].EndTime,
            UnderpassDescendDuration,
            0f
        );
        if (
            !IsSegmentClear(descend, raised, UnderpassLiftDuration, staticObstacles, surface, false)
        )
        {
            return false;
        }

        plan = AppendSegmentAndBuild(slideSegments, descend, raised);
        return true;
    }

    private static CounterUnderpassPlan AppendSegmentAndBuild(
        CounterUnderpassSegment[] prefixSegments,
        CounterUnderpassSegment tail,
        CounterUpperLiftTrack[] tracks
    )
    {
        var all = new CounterUnderpassSegment[prefixSegments.Length + 1];
        Array.Copy(prefixSegments, all, prefixSegments.Length);
        all[^1] = tail;
        return new CounterUnderpassPlan(
            isValid: true,
            UnderpassLiftDuration,
            tail.EndTime,
            UnderpassSettleDuration,
            all,
            tracks
        );
    }

    private static bool TryPrepareRaisedTracks(
        CounterPlacement start,
        CounterUpperLiftTrack[] baseTracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUpperLiftTrack[] raisedTracks
    )
    {
        float minHeldBase = float.PositiveInfinity;
        for (int i = 0; i < baseTracks.Length; i++)
        {
            if (baseTracks[i].Held.BaseUp < minHeldBase)
            {
                minHeldBase = baseTracks[i].Held.BaseUp;
            }
        }

        float extraLift = MathF.Max(0f, start.TopUp + UnderpassExtraClearance - minHeldBase);
        if (extraLift > 0.05f)
        {
            raisedTracks = [];
            return false;
        }

        raisedTracks = extraLift > 0.0001f ? RaiseTracks(baseTracks, extraLift) : baseTracks;
        return extraLift <= 0.0001f || AreUpperTracksClear(raisedTracks, staticObstacles, surface);
    }

    private static CounterUpperLiftTrack[] RaiseTracks(
        CounterUpperLiftTrack[] baseTracks,
        float extraLift
    )
    {
        var raised = new CounterUpperLiftTrack[baseTracks.Length];
        for (int i = 0; i < baseTracks.Length; i++)
        {
            CounterUpperLiftTrack t = baseTracks[i];
            raised[i] = new CounterUpperLiftTrack(
                t.Before,
                t.Held.AtBase(t.Held.BaseUp + extraLift),
                t.After
            );
        }

        return raised;
    }

    private static bool TryBuildStagedApproachUnderpass(
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        plan = default!;
        var candidates = new List<(float X, float Y)>(24);
        CollectStagedApproachPoints(end, tracks, surface, candidates);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (
                TryBuildSingleStagedApproach(
                    end,
                    candidates[i],
                    tracks,
                    staticObstacles,
                    surface,
                    out plan
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryBuildSingleStagedApproach(
        CounterPlacement end,
        (float X, float Y) point,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        const float stagedRevealHeight = 0.12f;
        CounterPlacement approachLow = WithPose(end, point.X, point.Y, end.BaseUp, end.YawDeg);
        CounterPlacement approachHigh = WithPose(
            end,
            point.X,
            point.Y,
            end.BaseUp + stagedRevealHeight,
            end.YawDeg
        );
        var revealDrop = new CounterUnderpassSegment(
            approachHigh,
            approachLow,
            0f,
            UnderpassLiftDuration,
            0f
        );
        if (
            IsSegmentClear(
                revealDrop,
                tracks,
                UnderpassLiftDuration,
                staticObstacles,
                surface,
                true
            )
            && TryPlanLowHorizontalPath(
                approachLow,
                end,
                UnderpassLiftDuration,
                tracks,
                staticObstacles,
                surface,
                out CounterUnderpassSegment[] slideSegments
            )
        )
        {
            var all = new CounterUnderpassSegment[1 + slideSegments.Length];
            all[0] = revealDrop;
            Array.Copy(slideSegments, 0, all, 1, slideSegments.Length);
            plan = new CounterUnderpassPlan(
                isValid: true,
                UnderpassLiftDuration,
                all[^1].EndTime,
                UnderpassSettleDuration,
                all,
                tracks,
                isStagedReveal: true,
                isDeferredTargetReveal: false
            );
            return true;
        }

        plan = default!;
        return false;
    }

    private static void CollectStagedApproachPoints(
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        CounterSurface? surface,
        List<(float X, float Y)> target
    )
    {
        float halfW = end.FootprintW * 0.5f;
        float halfD = end.FootprintD * 0.5f;
        if (surface is not null)
        {
            AddBoundedPoint(
                target,
                surface.GoodsAnchor.X,
                surface.GoodsAnchor.Y,
                halfW,
                halfD,
                surface
            );
            AddBoundedPoint(target, surface.GoodsAnchor.X, end.CenterY, halfW, halfD, surface);
        }

        if (!TryComputeUpperBounds(tracks, out CounterZoneBounds upperBounds))
        {
            return;
        }

        AddBoundedPoint(
            target,
            upperBounds.MinX - halfW - UnderpassDetourPadding,
            end.CenterY,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(
            target,
            upperBounds.MaxX + halfW + UnderpassDetourPadding,
            end.CenterY,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(
            target,
            end.CenterX,
            upperBounds.MinY - halfD - UnderpassDetourPadding,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(
            target,
            end.CenterX,
            upperBounds.MaxY + halfD + UnderpassDetourPadding,
            halfW,
            halfD,
            surface
        );
    }

    private static bool TryBuildInPlaceDescentUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        Span<float> targetYaws = [end.YawDeg, start.YawDeg];
        for (int yi = 0; yi < targetYaws.Length; yi++)
        {
            CounterPlacement lowered = WithPose(
                start,
                start.CenterX,
                start.CenterY,
                end.BaseUp,
                targetYaws[yi]
            );
            var descend = new CounterUnderpassSegment(
                start,
                lowered,
                0f,
                UnderpassLiftDuration,
                0f
            );
            if (
                IsSegmentClear(
                    descend,
                    tracks,
                    UnderpassLiftDuration,
                    staticObstacles,
                    surface,
                    true
                )
                && TryPlanLowHorizontalPath(
                    lowered,
                    end,
                    UnderpassLiftDuration,
                    tracks,
                    staticObstacles,
                    surface,
                    out CounterUnderpassSegment[] slideSegments
                )
            )
            {
                plan = PrependSegmentAndBuild(descend, slideSegments, tracks);
                return true;
            }
        }

        plan = default!;
        return false;
    }

    private static CounterUnderpassPlan PrependSegmentAndBuild(
        CounterUnderpassSegment prefix,
        CounterUnderpassSegment[] slideSegments,
        CounterUpperLiftTrack[] tracks
    )
    {
        var all = new CounterUnderpassSegment[1 + slideSegments.Length];
        all[0] = prefix;
        Array.Copy(slideSegments, 0, all, 1, slideSegments.Length);
        return new CounterUnderpassPlan(
            isValid: true,
            UnderpassLiftDuration,
            all[^1].EndTime,
            UnderpassSettleDuration,
            all,
            tracks
        );
    }

    private static bool TryBuildApproachDescentUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan
    )
    {
        var approaches = new List<(float X, float Y)>(16);
        CollectApproachPoints(start, end, staticObstacles, surface, approaches);
        float lowHeight = MathF.Min(start.BaseUp, UnderpassMaxLowHeight);
        CounterUnderpassPlan? best = null;
        float bestLength = float.PositiveInfinity;
        for (int i = 0; i < approaches.Count; i++)
        {
            if (
                TryBuildSingleApproach(
                    start,
                    end,
                    approaches[i],
                    lowHeight,
                    tracks,
                    staticObstacles,
                    surface,
                    out CounterUnderpassPlan candidate,
                    out float length
                )
                && length < bestLength
            )
            {
                bestLength = length;
                best = candidate;
            }
        }

        plan = best!;
        return best is not null;
    }

    private static bool TryBuildSingleApproach(
        CounterPlacement start,
        CounterPlacement end,
        (float X, float Y) point,
        float lowHeight,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassPlan plan,
        out float length
    )
    {
        plan = default!;
        length = float.PositiveInfinity;
        CounterPlacement approachHigh = WithPose(start, point.X, point.Y, lowHeight, end.YawDeg);
        CounterPlacement approachLow = WithPose(start, point.X, point.Y, end.BaseUp, end.YawDeg);
        var seg1 = new CounterUnderpassSegment(start, approachHigh, 0f, UnderpassLiftDuration, 0f);
        var seg2 = new CounterUnderpassSegment(
            approachHigh,
            approachLow,
            UnderpassLiftDuration,
            UnderpassDescendDuration,
            0f
        );
        if (
            !IsSegmentClear(seg1, tracks, UnderpassLiftDuration, staticObstacles, surface, true)
            || !IsSegmentClear(seg2, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
            || !TryPlanLowHorizontalPath(
                approachLow,
                end,
                seg2.EndTime,
                tracks,
                staticObstacles,
                surface,
                out CounterUnderpassSegment[] slideSegments
            )
        )
        {
            return false;
        }

        length =
            Distance2D(start.CenterX, start.CenterY, point.X, point.Y)
            + HorizontalPathLength(slideSegments);
        var all = new CounterUnderpassSegment[2 + slideSegments.Length];
        all[0] = seg1;
        all[1] = seg2;
        Array.Copy(slideSegments, 0, all, 2, slideSegments.Length);
        plan = new CounterUnderpassPlan(
            isValid: true,
            UnderpassLiftDuration,
            all[^1].EndTime,
            UnderpassSettleDuration,
            all,
            tracks
        );
        return true;
    }

    private static bool TryPlanLowHorizontalPath(
        CounterPlacement from,
        CounterPlacement to,
        float startTime,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassSegment[] segments
    )
    {
        float dist = Distance2D(from.CenterX, from.CenterY, to.CenterX, to.CenterY);
        float duration = Clamp(
            dist / UnderpassSlideSpeed,
            UnderpassMinSlideDuration,
            UnderpassMaxSlideDuration
        );
        Span<float> arcs = [UnderpassMaxSlideArc, 0f];
        for (int ai = 0; ai < arcs.Length; ai++)
        {
            var direct = new CounterUnderpassSegment(from, to, startTime, duration, arcs[ai]);
            if (
                IsSegmentClear(
                    direct,
                    tracks,
                    UnderpassLiftDuration,
                    staticObstacles,
                    surface,
                    checkMovingUpper: false
                )
            )
            {
                segments = [direct];
                return true;
            }
        }

        return TryPlanLowHorizontalDetour(
            from,
            to,
            startTime,
            tracks,
            staticObstacles,
            surface,
            out segments
        );
    }

    private static bool TryPlanLowHorizontalDetour(
        CounterPlacement from,
        CounterPlacement to,
        float startTime,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassSegment[] segments
    )
    {
        var corners = new List<(float X, float Y)>(32);
        CollectDetourCorners(from, to, staticObstacles, surface, corners);
        CounterUnderpassSegment[]? best = null;
        float bestLength = float.PositiveInfinity;
        for (int i = 0; i < corners.Count; i++)
        {
            if (
                TryBuildCornerDetour(
                    from,
                    to,
                    corners[i],
                    startTime,
                    bestLength,
                    tracks,
                    staticObstacles,
                    surface,
                    out CounterUnderpassSegment[] candidate,
                    out float length
                )
            )
            {
                bestLength = length;
                best = candidate;
            }
        }

        if (best is not null)
        {
            segments = best;
            return true;
        }

        return TryPlanTwoCornerBypass(
            from,
            to,
            startTime,
            tracks,
            staticObstacles,
            surface,
            out segments
        );
    }

    private static bool TryPlanTwoCornerBypass(
        CounterPlacement from,
        CounterPlacement to,
        float startTime,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassSegment[] segments
    )
    {
        float halfW = to.FootprintW * 0.5f;
        float halfD = to.FootprintD * 0.5f;
        CounterUnderpassSegment[]? best = null;
        float bestLength = float.PositiveInfinity;
        for (int i = 0; i < staticObstacles.Count; i++)
        {
            CounterZoneBounds rect = staticObstacles[i].Footprint;
            Span<float> clearYs =
            [
                rect.MinY - halfD - UnderpassDetourPadding,
                rect.MaxY + halfD + UnderpassDetourPadding,
            ];
            float x1 =
                from.CenterX <= to.CenterX
                    ? rect.MinX - halfW - UnderpassDetourPadding
                    : rect.MaxX + halfW + UnderpassDetourPadding;
            float x2 =
                from.CenterX <= to.CenterX
                    ? rect.MaxX + halfW + UnderpassDetourPadding
                    : rect.MinX - halfW - UnderpassDetourPadding;
            for (int yi = 0; yi < clearYs.Length; yi++)
            {
                if (
                    TryBuildThreeSegmentDetour(
                        from,
                        to,
                        (x1, clearYs[yi]),
                        (x2, clearYs[yi]),
                        startTime,
                        bestLength,
                        tracks,
                        staticObstacles,
                        surface,
                        out CounterUnderpassSegment[] candidate,
                        out float len
                    )
                )
                {
                    bestLength = len;
                    best = candidate;
                }
            }
        }

        segments = best ?? [];
        return best is not null;
    }

    private static bool TryBuildThreeSegmentDetour(
        CounterPlacement from,
        CounterPlacement to,
        (float X, float Y) p1,
        (float X, float Y) p2,
        float startTime,
        float bestLength,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassSegment[] candidate,
        out float total
    )
    {
        candidate = [];
        float d1 = Distance2D(from.CenterX, from.CenterY, p1.X, p1.Y);
        float d2 = Distance2D(p1.X, p1.Y, p2.X, p2.Y);
        float d3 = Distance2D(p2.X, p2.Y, to.CenterX, to.CenterY);
        total = d1 + d2 + d3;
        if (total >= bestLength || total < 0.01f)
        {
            return false;
        }

        float totalDur = Clamp(
            total / UnderpassSlideSpeed,
            UnderpassMinSlideDuration,
            UnderpassMaxSlideDuration + 0.12f
        );
        float dur1 = MathF.Max(0.05f, totalDur * (d1 / total));
        float dur2 = MathF.Max(0.05f, totalDur * (d2 / total));
        float dur3 = MathF.Max(0.06f, totalDur - dur1 - dur2);
        CounterPlacement mid1 = WithPose(to, p1.X, p1.Y, to.BaseUp, to.YawDeg);
        CounterPlacement mid2 = WithPose(to, p2.X, p2.Y, to.BaseUp, to.YawDeg);
        var seg1 = new CounterUnderpassSegment(from, mid1, startTime, dur1, 0f);
        var seg2 = new CounterUnderpassSegment(mid1, mid2, seg1.EndTime, dur2, 0f);
        if (
            !IsSegmentClear(seg1, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
            || !IsSegmentClear(seg2, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
        )
        {
            return false;
        }

        var seg3 = new CounterUnderpassSegment(mid2, to, seg2.EndTime, dur3, UnderpassMaxSlideArc);
        if (IsSegmentClear(seg3, tracks, UnderpassLiftDuration, staticObstacles, surface, false))
        {
            candidate = [seg1, seg2, seg3];
            return true;
        }

        CounterPlacement mid3 = WithPose(to, p2.X, to.CenterY, to.BaseUp, to.YawDeg);
        float dur3a = MathF.Max(0.05f, dur3 * 0.5f);
        float dur3b = MathF.Max(0.05f, dur3 - dur3a);
        var seg3a = new CounterUnderpassSegment(mid2, mid3, seg2.EndTime, dur3a, 0f);
        var seg3b = new CounterUnderpassSegment(
            mid3,
            to,
            seg3a.EndTime,
            dur3b,
            UnderpassMaxSlideArc
        );
        if (
            IsSegmentClear(seg3a, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
            && IsSegmentClear(seg3b, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
        )
        {
            candidate = [seg1, seg2, seg3a, seg3b];
            return true;
        }

        return false;
    }

    private static bool TryBuildCornerDetour(
        CounterPlacement from,
        CounterPlacement to,
        (float X, float Y) corner,
        float startTime,
        float bestLength,
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        out CounterUnderpassSegment[] candidate,
        out float total
    )
    {
        candidate = [];
        float d1 = Distance2D(from.CenterX, from.CenterY, corner.X, corner.Y);
        float d2 = Distance2D(corner.X, corner.Y, to.CenterX, to.CenterY);
        total = d1 + d2;
        if (total >= bestLength || d1 < 0.005f || d2 < 0.005f)
        {
            return false;
        }

        float totalDur = Clamp(
            total / UnderpassSlideSpeed,
            UnderpassMinSlideDuration,
            UnderpassMaxSlideDuration + 0.08f
        );
        float dur1 = MathF.Max(0.06f, totalDur * (d1 / total));
        float dur2 = MathF.Max(0.06f, totalDur - dur1);
        CounterPlacement mid = WithPose(to, corner.X, corner.Y, to.BaseUp, to.YawDeg);
        var seg1 = new CounterUnderpassSegment(from, mid, startTime, dur1, 0f);
        var seg2 = new CounterUnderpassSegment(mid, to, seg1.EndTime, dur2, UnderpassMaxSlideArc);
        if (
            !IsSegmentClear(seg1, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
            || !IsSegmentClear(seg2, tracks, UnderpassLiftDuration, staticObstacles, surface, false)
        )
        {
            return false;
        }

        candidate = [seg1, seg2];
        return true;
    }

    private static void CollectApproachPoints(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        List<(float X, float Y)> target
    )
    {
        float halfW = end.FootprintW * 0.5f;
        float halfD = end.FootprintD * 0.5f;
        AddBoundedPoint(
            target,
            (start.CenterX + end.CenterX) * 0.5f,
            start.CenterY,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(
            target,
            (start.CenterX + end.CenterX) * 0.5f,
            end.CenterY,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(target, start.CenterX, end.CenterY, halfW, halfD, surface);
        AddBoundedPoint(target, end.CenterX, start.CenterY, halfW, halfD, surface);
        for (int i = 0; i < staticObstacles.Count; i++)
        {
            CounterZoneBounds f = staticObstacles[i].Footprint;
            AddBoundedPoint(
                target,
                f.MaxX + halfW + UnderpassDetourPadding,
                start.CenterY,
                halfW,
                halfD,
                surface
            );
            AddBoundedPoint(
                target,
                f.MinX - halfW - UnderpassDetourPadding,
                start.CenterY,
                halfW,
                halfD,
                surface
            );
            AddBoundedPoint(
                target,
                start.CenterX,
                f.MaxY + halfD + UnderpassDetourPadding,
                halfW,
                halfD,
                surface
            );
            AddBoundedPoint(
                target,
                start.CenterX,
                f.MinY - halfD - UnderpassDetourPadding,
                halfW,
                halfD,
                surface
            );
        }
    }

    private static void CollectDetourCorners(
        CounterPlacement from,
        CounterPlacement to,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        List<(float X, float Y)> target
    )
    {
        float halfW = to.FootprintW * 0.5f;
        float halfD = to.FootprintD * 0.5f;
        AddBoundedPoint(target, from.CenterX, to.CenterY, halfW, halfD, surface);
        AddBoundedPoint(target, to.CenterX, from.CenterY, halfW, halfD, surface);
        if (surface is not null)
        {
            CollectSurfaceDetourCorners(from, to, halfW, halfD, surface, target);
        }

        for (int i = 0; i < staticObstacles.Count; i++)
        {
            CounterPlacement obs = staticObstacles[i];
            if (obs.TopUp > to.BaseUp && to.TopUp + UnderpassMaxSlideArc > obs.BaseUp)
            {
                AddObstacleCorners(obs.Footprint, halfW, halfD, surface, target);
            }
        }
    }

    private static void CollectSurfaceDetourCorners(
        CounterPlacement from,
        CounterPlacement to,
        float halfW,
        float halfD,
        CounterSurface surface,
        List<(float X, float Y)> target
    )
    {
        float midX = (from.CenterX + to.CenterX) * 0.5f;
        CounterZoneBounds sup = surface.SupportBounds;
        AddBoundedPoint(
            target,
            surface.GoodsAnchor.X,
            surface.GoodsAnchor.Y,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(
            target,
            surface.BaggingAnchor.X,
            surface.BaggingAnchor.Y,
            halfW,
            halfD,
            surface
        );
        AddBoundedPoint(target, midX, sup.MaxY - halfD - 0.002f, halfW, halfD, surface);
        AddBoundedPoint(target, midX, sup.MinY + halfD + 0.002f, halfW, halfD, surface);
        IReadOnlyList<CounterPropObstacle> props = surface.Obstacles;
        for (int i = 0; i < props.Count; i++)
        {
            if (
                props[i]
                    .OverlapsVertical(
                        to.BaseUp,
                        to.TopUp + UnderpassMaxSlideArc,
                        surface.VerticalClearance
                    )
            )
            {
                AddObstacleCorners(props[i].Footprint2D, halfW, halfD, surface, target);
            }
        }
    }

    private static void AddObstacleCorners(
        CounterZoneBounds rect,
        float halfW,
        float halfD,
        CounterSurface? surface,
        List<(float X, float Y)> target
    )
    {
        float left = rect.MinX - halfW - UnderpassDetourPadding;
        float right = rect.MaxX + halfW + UnderpassDetourPadding;
        float back = rect.MinY - halfD - UnderpassDetourPadding;
        float front = rect.MaxY + halfD + UnderpassDetourPadding;
        AddBoundedPoint(target, left, back, halfW, halfD, surface);
        AddBoundedPoint(target, right, back, halfW, halfD, surface);
        AddBoundedPoint(target, left, front, halfW, halfD, surface);
        AddBoundedPoint(target, right, front, halfW, halfD, surface);
    }

    private static void AddBoundedPoint(
        List<(float X, float Y)> target,
        float x,
        float y,
        float halfW,
        float halfD,
        CounterSurface? surface
    )
    {
        if (surface is not null)
        {
            CounterZoneBounds sup = surface.SupportBounds;
            if (
                x - halfW < sup.MinX
                || x + halfW > sup.MaxX
                || y - halfD < sup.MinY
                || y + halfD > sup.MaxY
            )
            {
                return;
            }
        }

        target.Add((x, y));
    }
}
