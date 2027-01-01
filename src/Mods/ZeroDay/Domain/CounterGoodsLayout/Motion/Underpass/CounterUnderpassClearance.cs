using System;
using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterFlightPlanner
{
    /// <summary>Computes the union 3D AABB swept by all participants of an underpass plan.</summary>
    public static CounterBox3D ComputeUnderpassSweptBox(CounterUnderpassPlan plan) =>
        ComputeUnderpassSweptBox(plan, out _);

    /// <summary>Returns the combined swept box and the incoming participant's own swept box.</summary>
    public static CounterBox3D ComputeUnderpassSweptBox(
        CounterUnderpassPlan plan,
        out CounterBox3D incoming
    )
    {
        incoming = ComputeUnderpassIncomingSweptBox(plan);
        CounterBox3D swept = incoming;
        for (int u = 0; u < plan.UpperTracks.Count; u++)
        {
            CounterBox3D upper = ComputeUnderpassUpperSweptBox(plan.UpperTracks[u]);
            swept = u == 0 && plan.IncomingSegments.Count == 0 ? upper : UnionBox(swept, upper);
        }

        return swept;
    }

    private static CounterBox3D ComputeUnderpassIncomingSweptBox(CounterUnderpassPlan plan)
    {
        if (plan.IncomingSegments.Count == 0)
        {
            return default;
        }

        CounterBox3D swept = SampleUnderpassIncomingBox(plan, 0f);
        for (int step = 1; step <= ValidationSamples; step++)
        {
            float time = plan.TotalDuration * ((float)step / ValidationSamples);
            swept = UnionBox(swept, SampleUnderpassIncomingBox(plan, time));
        }

        return swept;
    }

    /// <summary>Computes the swept box for one lifted support-column participant.</summary>
    public static CounterBox3D ComputeUnderpassUpperSweptBox(CounterUpperLiftTrack track) =>
        UnionBox(
            UnionBox(RestingBox(track.Before), RestingBox(track.Held)),
            RestingBox(track.After)
        );

    public static CounterPlacement SampleUnderpassIncoming(CounterUnderpassPlan plan, float time)
    {
        IReadOnlyList<CounterUnderpassSegment> segments = plan.IncomingSegments;
        if (segments.Count == 0)
        {
            return default;
        }

        if (time <= segments[0].StartTime)
        {
            return segments[0].From;
        }

        for (int i = 0; i < segments.Count; i++)
        {
            CounterUnderpassSegment seg = segments[i];
            if (time <= seg.EndTime || i == segments.Count - 1)
            {
                return SampleUnderpassSegment(seg, time);
            }
        }

        return segments[^1].To;
    }

    public static CounterPlacement SampleUnderpassUpper(
        CounterUnderpassPlan plan,
        int trackIndex,
        float time
    )
    {
        CounterUpperLiftTrack track = plan.UpperTracks[trackIndex];
        if (time <= 0f)
        {
            return track.Before;
        }

        if (time < plan.LiftDuration && plan.LiftDuration > 1e-5f)
        {
            float s = EaseQuintic(time / plan.LiftDuration);
            return InterpolatePlacement(track.Before, track.Held, s, arcHeight: 0f);
        }

        if (time <= plan.SlideEndTime)
        {
            return track.Held;
        }

        if (time < plan.TotalDuration && plan.SettleDuration > 1e-5f)
        {
            float s = EaseQuintic((time - plan.SlideEndTime) / plan.SettleDuration);
            return InterpolatePlacement(track.Held, track.After, s, arcHeight: 0f);
        }

        return track.After;
    }

    public static CounterBox3D SampleUnderpassIncomingBox(CounterUnderpassPlan plan, float time) =>
        RestingBox(SampleUnderpassIncoming(plan, time));

    public static CounterBox3D SampleUnderpassUpperBox(
        CounterUnderpassPlan plan,
        int trackIndex,
        float time
    ) => RestingBox(SampleUnderpassUpper(plan, trackIndex, time));

    private static bool IsSegmentClear(
        CounterUnderpassSegment segment,
        CounterUpperLiftTrack[] tracks,
        float liftDuration,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface,
        bool checkMovingUpper
    )
    {
        for (int step = 0; step <= ValidationSamples; step++)
        {
            float frac = (float)step / ValidationSamples;
            float time = segment.StartTime + segment.Duration * frac;
            CounterPlacement pose = SampleUnderpassSegment(segment, time);
            CounterBox3D box = RestingBox(pose);
            if (
                surface is not null
                && !surface.IsBoxSupportedAndClear(box, FlightPropLateralMargin)
            )
            {
                return false;
            }

            for (int i = 0; i < staticObstacles.Count; i++)
            {
                if (box.Intersects(RestingBox(staticObstacles[i])))
                {
                    return false;
                }
            }

            if (HitsUpperCeiling(box, tracks, liftDuration, time, checkMovingUpper))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HitsUpperCeiling(
        CounterBox3D incoming,
        CounterUpperLiftTrack[] tracks,
        float liftDuration,
        float time,
        bool checkMovingUpper
    )
    {
        for (int i = 0; i < tracks.Length; i++)
        {
            CounterPlacement upper = checkMovingUpper
                ? SampleLiftOnly(tracks[i], liftDuration, time)
                : tracks[i].Held;
            CounterBox3D upperBox = RestingBox(upper);
            bool overlaps2D =
                MathF.Min(incoming.MaxX, upperBox.MaxX) - MathF.Max(incoming.MinX, upperBox.MinX)
                    > 0.0001f
                && MathF.Min(incoming.MaxY, upperBox.MaxY) - MathF.Max(incoming.MinY, upperBox.MinY)
                    > 0.0001f;
            if (!overlaps2D)
            {
                continue;
            }

            if (incoming.MaxUp > upperBox.MinUp - UnderpassMinCeilingClearance + 0.0001f)
            {
                return true;
            }
        }

        return false;
    }

    private static CounterPlacement SampleLiftOnly(
        CounterUpperLiftTrack track,
        float liftDuration,
        float time
    )
    {
        if (time <= 0f)
        {
            return track.Before;
        }

        if (time >= liftDuration || liftDuration <= 1e-5f)
        {
            return track.Held;
        }

        return InterpolatePlacement(
            track.Before,
            track.Held,
            EaseQuintic(time / liftDuration),
            arcHeight: 0f
        );
    }

    private static CounterUpperLiftTrack[] BuildUpperTracks(
        IReadOnlyList<CounterPlacement> liftedBefore,
        IReadOnlyList<CounterPlacement> liftedAfter
    )
    {
        int count = Math.Min(liftedBefore.Count, liftedAfter.Count);
        if (count == 0)
        {
            return [];
        }

        var tracks = new CounterUpperLiftTrack[count];
        for (int i = 0; i < count; i++)
        {
            CounterPlacement after = liftedAfter[i];
            CounterPlacement held = after.AtBase(after.BaseUp + UnderpassExtraClearance);
            tracks[i] = new CounterUpperLiftTrack(liftedBefore[i], held, after);
        }

        return tracks;
    }

    private static bool AreUpperTracksClear(
        CounterUpperLiftTrack[] tracks,
        IReadOnlyList<CounterPlacement> staticObstacles,
        CounterSurface? surface
    )
    {
        for (int i = 0; i < tracks.Length; i++)
        {
            CounterBox3D beforeBox = RestingBox(tracks[i].Before);
            CounterBox3D heldBox = RestingBox(tracks[i].Held);
            CounterBox3D afterBox = RestingBox(tracks[i].After);
            CounterBox3D sweep = UnionBox(UnionBox(beforeBox, heldBox), afterBox);
            if (
                surface is not null
                && !surface.IsBoxSupportedAndClear(sweep, FlightPropLateralMargin)
            )
            {
                return false;
            }

            for (int j = 0; j < staticObstacles.Count; j++)
            {
                if (sweep.Intersects(RestingBox(staticObstacles[j])))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static CounterPlacement SampleUnderpassSegment(
        CounterUnderpassSegment segment,
        float time
    )
    {
        if (time <= segment.StartTime)
        {
            return segment.From;
        }

        if (time >= segment.EndTime || segment.Duration <= 1e-5f)
        {
            return segment.To;
        }

        float s = EaseQuintic((time - segment.StartTime) / segment.Duration);
        return InterpolatePlacement(segment.From, segment.To, s, segment.ArcHeight);
    }

    private static CounterPlacement InterpolatePlacement(
        CounterPlacement from,
        CounterPlacement to,
        float s,
        float arcHeight
    )
    {
        float x = from.CenterX + (to.CenterX - from.CenterX) * s;
        float y = from.CenterY + (to.CenterY - from.CenterY) * s;
        float baseUp = from.BaseUp + (to.BaseUp - from.BaseUp) * s + arcHeight * 4f * s * (1f - s);
        float yaw = from.YawDeg + ShortestAngleDelta(from.YawDeg, to.YawDeg) * s;
        return WithPose(from, x, y, baseUp, yaw);
    }

    private static CounterPlacement WithPose(
        CounterPlacement template,
        float x,
        float y,
        float baseUp,
        float yawDeg
    ) =>
        CounterPlacement.FromPose(
            new CounterItemSpec(
                template.LineIndex,
                template.Upright ? CounterItemKind.UprightBox : CounterItemKind.FlatBase,
                template.ItemWidth,
                template.ItemDepth,
                template.ItemHeight,
                CanStandOnEnd: template.OnEnd
            ),
            x,
            y,
            baseUp,
            yawDeg,
            template.OnEnd
        );
}
