using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterSceneFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterMotionTests
{
    [Fact]
    public void ManagedSurfaceKeepsDoujinVisibleAfterScanningMangaAndRunsLowUnderpass()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        CounterItemSpec[] basket =
        [
            new(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(1, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(2, CounterItemKind.UprightBox, 0.210f, 0.060f, 0.300f),
            new(3, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.0193f),
            new(4, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.0193f),
            new(5, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            new(6, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            CounterItemSpec.RolledTapestry(7),
        ];
        var packer = new BaggingZonePacker(surface);
        IReadOnlyList<CounterPlacement> initial = CounterLayoutPlanner.PlanUnscanned(
            basket,
            surface
        );
        Assert.True(
            packer.TryPlace(basket[3], out CounterPlacement mangaBagged, out _, 2, initial)
        );
        CounterItemSpec[] remaining = basket.Where(static i => i.LineIndex != 3).ToArray();

        IReadOnlyList<CounterPlacement> afterManga = CounterLayoutPlanner.PlanUnscanned(
            remaining,
            surface,
            [mangaBagged]
        );
        CounterPlacement doujinStart = Assert.Single(afterManga, static p => p.LineIndex == 5);
        Assert.True(
            packer.TryPlace(basket[5], out CounterPlacement doujinTarget, out var liftedAfter, 1)
        );
        CounterUnderpassPlan underpass = CounterFlightPlanner.PlanUnderpass(
            doujinStart,
            doujinTarget,
            [mangaBagged],
            liftedAfter,
            staticObstacles: [],
            surface
        );
        UnderpassMotionAudit audit = SampleUnderpassAtSixtyHz(underpass, surface, []);

        Assert.Single(liftedAfter);
        Assert.True(underpass.IsValid);
        Assert.True(audit.MaxIncomingBaseUp <= 0.025f);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportFrames);
    }

    [Theory]
    [InlineData(0.020f)]
    [InlineData(0.000f)]
    public void DoujinInsertionUnderBaggedMangaStaysLowClearsCeilingAndEveryPropAtSixtyHz(
        float startBaseUp
    )
    {
        CounterSurface surface = MainTillSurface();
        var mangaSpec = new CounterItemSpec(
            0,
            CounterItemKind.FlatStackable,
            0.128f,
            0.182f,
            0.0193f
        );
        var doujinSpec = new CounterItemSpec(
            1,
            CounterItemKind.FlatBase,
            0.1824f,
            0.2570f,
            0.0040f
        );
        var packer = new BaggingZonePacker(surface);
        Assert.True(packer.TryPlace(mangaSpec, out CounterPlacement mangaBefore, out _));
        Assert.True(
            packer.TryPlace(doujinSpec, out CounterPlacement doujinTarget, out var liftedAfter)
        );
        CounterPlacement doujinStart = CounterPlacement.FromPose(
            doujinSpec,
            centerX: 0.350f,
            centerY: 0.090f,
            baseUp: startBaseUp,
            yawDeg: 0f
        );

        CounterUnderpassPlan plan = CounterFlightPlanner.PlanUnderpass(
            doujinStart,
            doujinTarget,
            [mangaBefore],
            liftedAfter,
            staticObstacles: [],
            surface
        );
        UnderpassMotionAudit audit = SampleUnderpassAtSixtyHz(plan, surface, staticObstacles: []);

        Assert.True(plan.IsValid);
        Assert.True(
            audit.MaxIncomingBaseUp <= 0.025f,
            $"Expected low underpass <= 0.025m (no stratosphere launch), observed {audit.MaxIncomingBaseUp:F4}m."
        );
        Assert.True(
            audit.MinCeilingClearanceMeters >= 0.002f - 0.0001f,
            $"Expected >= 2mm ceiling clearance during slide, observed {audit.MinCeilingClearanceMeters * 1000f:F2} mm."
        );
        Assert.Equal(BaggingZonePacker.StackGapMeters, audit.FinalStackGapMeters, precision: 4);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.StaticObstacleOverlaps);
        Assert.Equal(0, audit.OutOfSupportFrames);
    }

    [Fact]
    public void DoujinInsertionAroundBlockingUprightBoxDetoursHorizontallyAtLowHeight()
    {
        CounterSurface surface = new(
            new CounterZoneBounds(-0.40f, 0.75f, -0.28f, 0.28f),
            [
                new("Rack_LOD0", 0.4886f, 0.7914f, -0.21102f, -0.050f, -0.0034f, 0.5585f),
                new("Printer_LOD0", 0.6645f, 0.8055f, -0.04372f, 0.12393f, -0.0035f, 0.14034f),
                new("RegisterBagStand", 0.6208f, 0.8185f, 0.1580f, 0.3008f, 0.0f, 0.045f),
            ],
            useSoftAnchors: true
        );
        var mangaSpec = new CounterItemSpec(
            0,
            CounterItemKind.FlatStackable,
            0.128f,
            0.182f,
            0.0193f
        );
        var doujinSpec = new CounterItemSpec(
            1,
            CounterItemKind.FlatBase,
            0.1824f,
            0.2570f,
            0.0040f
        );
        var blockerSpec = new CounterItemSpec(
            2,
            CounterItemKind.UprightBox,
            0.080f,
            0.080f,
            0.250f
        );
        var packer = new BaggingZonePacker(surface);
        Assert.True(packer.TryPlace(mangaSpec, out CounterPlacement mangaBefore, out _));
        Assert.True(
            packer.TryPlace(doujinSpec, out CounterPlacement doujinTarget, out var liftedAfter)
        );
        CounterPlacement doujinStart = CounterPlacement.FromPose(
            doujinSpec,
            centerX: -0.200f,
            centerY: 0.088f,
            baseUp: 0.000f,
            yawDeg: 0f
        );
        CounterPlacement blocker = CounterPlacement.FromPose(
            blockerSpec,
            centerX: 0.160f,
            centerY: 0.088f,
            baseUp: 0.000f,
            yawDeg: 0f
        );

        CounterUnderpassPlan plan = CounterFlightPlanner.PlanUnderpass(
            doujinStart,
            doujinTarget,
            [mangaBefore],
            liftedAfter,
            [blocker],
            surface
        );
        UnderpassMotionAudit audit = SampleUnderpassAtSixtyHz(plan, surface, [blocker]);

        Assert.True(plan.IsValid);
        Assert.True(plan.IncomingSegments.Count >= 2);
        Assert.True(
            audit.MaxIncomingBaseUp <= CounterFlightPlanner.UnderpassMaxLowHeight,
            $"Expected low detour <= 0.04m, observed {audit.MaxIncomingBaseUp:F4}m."
        );
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.StaticObstacleOverlaps);
    }

    [Fact]
    public void OrdinaryScanFlightRespectsHardCeilingCapOverTallObstacles()
    {
        CounterSurface surface = MainTillSurface();
        var itemSpec = new CounterItemSpec(
            0,
            CounterItemKind.FlatStackable,
            0.128f,
            0.182f,
            0.016f
        );
        var tallSpec = new CounterItemSpec(1, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f);
        CounterPlacement start = CounterPlacement.FromPose(itemSpec, 0.330f, 0.080f, 0f, 0f);
        CounterPlacement end = CounterPlacement.FromPose(itemSpec, 0.540f, 0.080f, 0f, 0f);
        CounterPlacement blocker = CounterPlacement.FromPose(tallSpec, 0.435f, 0.080f, 0f, 0f);

        CounterFlightPlan flight = CounterFlightPlanner.PlanScanFlight(
            start,
            end,
            [blocker],
            startDelay: 0f,
            inserted: false,
            surface
        );
        float peakBase = MeasureFlightPeakBaseUp(flight);

        Assert.True(
            peakBase <= CounterFlightPlanner.HardFlightCeilingUp + 0.001f,
            $"Expected scan flight ceiling <= {CounterFlightPlanner.HardFlightCeilingUp:F2}m, observed {peakBase:F4}m."
        );
    }

    [Fact]
    public void LegacyInsertedScanFlightNeverInvokesStratosphereOverflightLift()
    {
        CounterSurface surface = MainTillSurface();
        var doujinSpec = new CounterItemSpec(
            1,
            CounterItemKind.FlatBase,
            0.1824f,
            0.2570f,
            0.0040f
        );
        var mangaSpec = new CounterItemSpec(
            0,
            CounterItemKind.FlatStackable,
            0.128f,
            0.182f,
            0.0193f
        );
        CounterPlacement start = CounterPlacement.FromPose(doujinSpec, 0.200f, 0.130f, 0.020f, 0f);
        CounterPlacement end = CounterPlacement.FromPose(doujinSpec, 0.520f, 0.088f, 0.000f, 0f);
        CounterPlacement liftedManga = CounterPlacement.FromPose(
            mangaSpec,
            0.520f,
            0.088f,
            0.005f,
            0f
        );

        CounterFlightPlan flight = CounterFlightPlanner.PlanScanFlight(
            start,
            end,
            [liftedManga],
            startDelay: 0.11f,
            inserted: true,
            surface
        );
        float peakBase = MeasureFlightPeakBaseUp(flight);

        Assert.True(
            peakBase <= 0.045f,
            $"Inserted flight must stay low and never launch, observed {peakBase:F4}m."
        );
    }

    [Fact]
    public void BlockedUnderpassFromFarLeftUsesValidatedStagedFallbackWithoutClippingBaggedSheet()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        var goodsSpec0 = new CounterItemSpec(
            0,
            CounterItemKind.FlatStackable,
            0.080f,
            0.180f,
            0.015f
        );
        var doujinSpec1 = new CounterItemSpec(
            1,
            CounterItemKind.FlatBase,
            0.1844f,
            0.2590f,
            0.0082f
        );
        var goodsSpec2 = new CounterItemSpec(
            2,
            CounterItemKind.FlatStackable,
            0.080f,
            0.180f,
            0.015f
        );
        var doujinSpec3 = new CounterItemSpec(
            3,
            CounterItemKind.FlatBase,
            0.1844f,
            0.2590f,
            0.0082f
        );
        var packer = new BaggingZonePacker(surface);
        Assert.True(packer.TryPlace(goodsSpec0, out CounterPlacement g0, out _));
        Assert.True(packer.TryPlace(doujinSpec1, out CounterPlacement d1, out var lifted1));
        g0 = lifted1.Single(static p => p.LineIndex == 0);
        Assert.True(packer.TryPlace(goodsSpec2, out CounterPlacement g2, out _));
        Assert.True(packer.TryPlace(doujinSpec3, out CounterPlacement d3Target, out var lifted3));
        CounterPlacement d3FarLeftStart = CounterPlacement.FromPose(
            doujinSpec3,
            centerX: -0.0888f,
            centerY: -0.1647f,
            baseUp: 0f,
            yawDeg: 92f
        );

        CounterUnderpassPlan direct = CounterFlightPlanner.PlanUnderpass(
            d3FarLeftStart,
            d3Target,
            [g0, g2],
            lifted3,
            [d1],
            surface
        );
        CounterUnderpassPlan staged = CounterFlightPlanner.PlanStagedUnderpass(
            d3Target,
            [g0, g2],
            lifted3,
            [d1],
            surface
        );
        UnderpassMotionAudit audit = SampleUnderpassAtSixtyHz(staged, surface, [d1]);

        Assert.False(direct.IsValid);
        Assert.True(staged.IsValid);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.StaticObstacleOverlaps);
        Assert.Equal(0, audit.OutOfSupportFrames);
        Assert.True(audit.MinCeilingClearanceMeters >= 0.002f - 0.0002f);
    }

    [Fact]
    public void OrdinaryFlightNeverReturnsUnvalidatedRouteWhenFullWidthWallBlocksPath()
    {
        var wall = new CounterPropObstacle("FullWall", -0.05f, 0.05f, -0.35f, 0.35f, 0f, 0.90f);
        var surface = new CounterSurface(
            new CounterZoneBounds(-0.60f, 0.60f, -0.28f, 0.28f),
            [wall],
            useSoftAnchors: true
        );
        var figure = new CounterItemSpec(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f);
        CounterPlacement start = CounterPlacement.FromPose(figure, -0.35f, 0f, 0f, 0f);
        CounterPlacement end = CounterPlacement.FromPose(figure, 0.35f, 0f, 0f, 0f);

        CounterFlightPlan plan = CounterFlightPlanner.PlanScanFlight(
            start,
            end,
            [],
            startDelay: 0f,
            inserted: false,
            surface
        );

        Assert.False(plan.IsValid);
    }

    [Fact]
    public void OrdinaryFlightForDakimakuraPackAndFigureEitherClearsEveryMainTillPropOrReturnsNoRoute()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        var pack = new CounterItemSpec(0, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f);
        var figure = new CounterItemSpec(1, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f);
        CounterPlacement packStart = CounterPlacement.FromPose(pack, 0.06f, -0.22f, 0f, 0f);
        CounterPlacement packEnd = CounterPlacement.FromPose(pack, 0.56f, 0.18f, 0f, 0f);
        CounterPlacement figStart = CounterPlacement.FromPose(figure, -0.10f, -0.16f, 0f, 0f);
        CounterPlacement figEnd = CounterPlacement.FromPose(figure, 0.36f, 0.08f, 0f, 0f);

        CounterFlightPlan packPlan = CounterFlightPlanner.PlanScanFlight(
            packStart,
            packEnd,
            [],
            0f,
            false,
            surface
        );
        CounterFlightPlan figPlan = CounterFlightPlanner.PlanScanFlight(
            figStart,
            figEnd,
            [packEnd],
            0f,
            false,
            surface
        );

        Assert.True(!packPlan.IsValid || CountFlightPropOverlaps(packPlan, surface) == 0);
        Assert.True(!figPlan.IsValid || CountFlightPropOverlaps(figPlan, surface) == 0);
    }

    private static int CountFlightPropOverlaps(CounterFlightPlan plan, CounterSurface surface)
    {
        int overlaps = 0;
        int frames = Math.Max(1, (int)MathF.Ceiling(plan.TotalDuration * 60f));
        for (int f = 0; f <= frames; f++)
        {
            CounterBox3D box = CounterFlightPlanner.SamplePlan(plan, f / 60f);
            for (int p = 0; p < surface.Obstacles.Count; p++)
            {
                if (box.Intersects(surface.Obstacles[p].AsBox3D(), 0.001f))
                {
                    overlaps++;
                }
            }
        }

        return overlaps;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct UnderpassMotionAudit(
        float MaxIncomingBaseUp,
        float MinCeilingClearanceMeters,
        float FinalStackGapMeters,
        int PropOverlaps,
        int StaticObstacleOverlaps,
        int OutOfSupportFrames
    );

    private static UnderpassMotionAudit SampleUnderpassAtSixtyHz(
        CounterUnderpassPlan plan,
        CounterSurface surface,
        IReadOnlyList<CounterPlacement> staticObstacles
    )
    {
        int frames = (int)MathF.Ceiling(plan.TotalDuration * 60f);
        float maxIncomingBase = 0f;
        float minCeilingClearance = float.PositiveInfinity;
        int propOverlaps = 0;
        int staticOverlaps = 0;
        int outOfSupport = 0;

        for (int f = 0; f <= frames; f++)
        {
            float t = MathF.Min(plan.TotalDuration, f / 60f);
            CounterPlacement inc = CounterFlightPlanner.SampleUnderpassIncoming(plan, t);
            CounterBox3D incBox = CounterFlightPlanner.RestingBox(inc);
            if (inc.BaseUp > maxIncomingBase)
            {
                maxIncomingBase = inc.BaseUp;
            }

            if (!surface.IsFootprintSupported(inc.Footprint))
            {
                outOfSupport++;
            }

            for (int k = 0; k < surface.Obstacles.Count; k++)
            {
                if (incBox.Intersects(surface.Obstacles[k].AsBox3D()))
                {
                    propOverlaps++;
                }
            }

            for (int s = 0; s < staticObstacles.Count; s++)
            {
                if (incBox.Intersects(CounterFlightPlanner.RestingBox(staticObstacles[s])))
                {
                    staticOverlaps++;
                }
            }

            if (t >= plan.LiftDuration && t <= plan.SlideEndTime)
            {
                for (int u = 0; u < plan.UpperTracks.Count; u++)
                {
                    CounterBox3D upBox = CounterFlightPlanner.SampleUnderpassUpperBox(plan, u, t);
                    bool overlaps2D =
                        MathF.Min(incBox.MaxX, upBox.MaxX) - MathF.Max(incBox.MinX, upBox.MinX)
                            > 0.0001f
                        && MathF.Min(incBox.MaxY, upBox.MaxY) - MathF.Max(incBox.MinY, upBox.MinY)
                            > 0.0001f;
                    if (overlaps2D)
                    {
                        float clearance = upBox.MinUp - incBox.MaxUp;
                        if (clearance < minCeilingClearance)
                        {
                            minCeilingClearance = clearance;
                        }
                    }
                }
            }
        }

        CounterPlacement finalIncoming = CounterFlightPlanner.SampleUnderpassIncoming(
            plan,
            plan.TotalDuration
        );
        CounterPlacement finalUpper = CounterFlightPlanner.SampleUnderpassUpper(
            plan,
            0,
            plan.TotalDuration
        );
        return new UnderpassMotionAudit(
            maxIncomingBase,
            minCeilingClearance,
            finalUpper.BaseUp - finalIncoming.TopUp,
            propOverlaps,
            staticOverlaps,
            outOfSupport
        );
    }

    private static float MeasureFlightPeakBaseUp(CounterFlightPlan flight)
    {
        float peak = 0f;
        int frames = (int)MathF.Ceiling(flight.TotalDuration * 60f);
        for (int f = 0; f <= frames; f++)
        {
            CounterBox3D box = CounterFlightPlanner.SamplePlan(flight, f / 60f);
            if (box.MinUp > peak)
            {
                peak = box.MinUp;
            }
        }

        return peak;
    }
}
