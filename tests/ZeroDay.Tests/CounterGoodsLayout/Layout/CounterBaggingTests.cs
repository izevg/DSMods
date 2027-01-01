using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterPackingFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterBaggingTests
{
    [Fact]
    public void IncrementalPackingKeepsScansInsideTheirZone()
    {
        var keepOut = new CounterZoneBounds(0.64f, 0.75f, 0.16f, 0.32f);
        var packer = new BaggingZonePacker(Bagging, keepOut);
        CounterItemSpec[] scans =
        [
            Box(3, 0.158f, 0.084f, 0.096f),
            Flat(1, 0.128f, 0.182f, 0.016f),
            Flat(2, 0.128f, 0.182f, 0.016f),
            CounterItemSpec.RolledTapestry(0),
        ];

        CounterPlacement[] placed = Pack(packer, scans);

        Assert.Equal(scans.Length, placed.Length);
        Assert.All(placed, placement => Assert.True(Bagging.Contains(placement.Footprint)));
        Assert.All(
            placed,
            static placement => Assert.True(placement.Footprint.MinX - Counter.MaxX >= 0.008f)
        );
        Assert.All(placed, placement => Assert.False(Overlap2D(placement.Footprint, keepOut)));
        Assert.Empty(Intersections(placed));
    }

    [Fact]
    public void MangaThenGoodsThenDoujinStayVisibleInShippingBaggingZone()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterPlacement[] initial = Pack(
            packer,
            [Flat(1, 0.128f, 0.182f, 0.016f), Flat(2, 0.08f, 0.12f, 0.02f)]
        );
        CounterItemSpec doujin = Base(3, 0.004f);

        bool placed = packer.TryPlace(doujin, out CounterPlacement foundation, out var lifted);

        Assert.True(placed);
        Assert.Equal(2, initial.Length);
        Assert.Equal(0f, foundation.BaseUp);
        Assert.Equal(new[] { 1, 2 }, lifted.Select(static p => p.LineIndex).Order());
        Assert.All(
            lifted,
            p =>
                Assert.Equal(
                    initial.Single(old => old.LineIndex == p.LineIndex).BaseUp
                        + doujin.Height
                        + BaggingZonePacker.StackGapMeters,
                    p.BaseUp,
                    precision: 5
                )
        );
        AssertShippingClearances(lifted.Append(foundation).ToArray());
    }

    [Fact]
    public void DoujinThenGoodsThenTcgBoxStayVisibleInShippingBaggingZone()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec[] order =
        [
            Base(0, 0.004f),
            Flat(1, 0.08f, 0.12f, 0.02f),
            new(2, CounterItemKind.UprightBox, 0.158f, 0.084f, 0.096f, CanStandOnEnd: true),
        ];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement box = Assert.Single(placed, static p => p.LineIndex == 2);
        Assert.True(box.Upright);
        Assert.True(box.OnEnd);
        Assert.Equal(0f, box.BaseUp);
        Assert.Equal(
            0.004f + BaggingZonePacker.StackGapMeters,
            Assert.Single(placed, static p => p.LineIndex == 1).BaseUp
        );
        AssertShippingClearances(placed);
    }

    [Fact]
    public void LiftLeavesAnOverhangingRollOnItsAdjacentPile()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterPlacement[] initial = Pack(
            packer,
            [
                Flat(0, 0.065f, 0.194f, 0.03f),
                Flat(1, 0.130f, 0.077f, 0.008f),
                CounterItemSpec.RolledTapestry(2),
            ]
        );
        var smallSheet = new CounterItemSpec(3, CounterItemKind.FlatBase, 0.136f, 0.160f, 0.004f);

        bool placed = packer.TryPlace(smallSheet, out CounterPlacement foundation, out var lifted);

        Assert.True(
            placed,
            string.Join(Environment.NewLine, initial.Select(static p => p.ToString()))
        );
        CounterPlacement support = Assert.Single(initial, static p => p.LineIndex == 0);
        CounterPlacement roll = Assert.Single(initial, static p => p.LineIndex == 2);
        CounterPlacement liftedNeighbor = Assert.Single(lifted);
        Assert.Equal(1, liftedNeighbor.LineIndex);
        Assert.Equal(support.TopUp + BaggingZonePacker.StackGapMeters, roll.BaseUp);
        Assert.True(Overlap2D(roll.Footprint, foundation.Footprint));
        Assert.False(Overlap2D(support.Footprint, foundation.Footprint));
        AssertShippingClearances([support, roll, liftedNeighbor, foundation]);
    }

    [Fact]
    public void ASecondBaseSlidesAboveTheFirstBaseAndBelowTheRoll()
    {
        var packer = new BaggingZonePacker(Bagging);
        CounterPlacement[] initial = Pack(
            packer,
            [CounterItemSpec.RolledTapestry(0), Base(1, 0.004f)]
        );
        CounterItemSpec magazine = Base(2, 0.008f);

        bool placed = packer.TryPlace(magazine, out CounterPlacement second, out var lifted);

        Assert.True(placed);
        CounterPlacement first = Assert.Single(initial, static p => p.LineIndex == 1);
        CounterPlacement roll = Assert.Single(lifted, static p => p.LineIndex == 0);
        Assert.Equal(0f, first.BaseUp);
        Assert.Equal(first.TopUp + BaggingZonePacker.StackGapMeters, second.BaseUp, precision: 5);
        Assert.Equal(second.TopUp + BaggingZonePacker.StackGapMeters, roll.BaseUp, precision: 5);
        Assert.Empty(Intersections([first, second, roll]));
    }

    [Theory]
    [InlineData(false, 0.004f)]
    [InlineData(false, 0.008f)]
    [InlineData(true, 0.004f)]
    public void SecondBaseLiftsBothBaggedItems(bool startsWithTapestry, float secondThickness)
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec firstItem = OpeningStackItem(startsWithTapestry);
        CounterItemSpec[] order = [firstItem, Base(1, 0.004f), Flat(2, 0.08f, 0.12f, 0.02f)];
        CounterPlacement[] initial = Pack(packer, order);
        var lateBase = new CounterItemSpec(
            3,
            CounterItemKind.FlatBase,
            0.1844f,
            0.2590f,
            secondThickness
        );

        bool placed = packer.TryPlace(lateBase, out var second, out var lifted);

        Assert.Equal(order.Length, initial.Length);
        Assert.True(placed);
        CounterPlacement firstBase = Assert.Single(initial, static p => p.LineIndex == 1);
        CounterPlacement firstUpper = Assert.Single(initial, static p => p.LineIndex == 0);
        float firstUpperBase = firstBase.TopUp + BaggingZonePacker.StackGapMeters;
        Assert.Equal(firstUpperBase, firstUpper.BaseUp);
        float topOfFirstSupport = SupportingTop(startsWithTapestry, firstBase, firstUpper);
        Assert.Equal(
            topOfFirstSupport + BaggingZonePacker.StackGapMeters,
            Assert.Single(initial, static p => p.LineIndex == 2).BaseUp
        );
        Assert.Equal(firstUpperBase, second.BaseUp);
        Assert.Equal(new[] { 0, 2 }, lifted.Select(static p => p.LineIndex).Order());
        CounterPlacement raisedFirst = Assert.Single(lifted, static p => p.LineIndex == 0);
        Assert.Equal(second.TopUp + BaggingZonePacker.StackGapMeters, raisedFirst.BaseUp);
        float topOfSecondSupport = SupportingTop(startsWithTapestry, second, raisedFirst);
        Assert.Equal(
            topOfSecondSupport + BaggingZonePacker.StackGapMeters,
            Assert.Single(lifted, static p => p.LineIndex == 2).BaseUp
        );
        AssertShippingClearances(lifted.Append(firstBase).Append(second).ToArray());
    }

    [Fact]
    public void LateBaseCannotUseAnOrdinaryFlatItemAsItsSupport()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterPlacement[] initial = Pack(
            packer,
            [Flat(0, 0.182f, 0.257f, 0.02f), CounterItemSpec.RolledTapestry(1)]
        );

        bool placed = packer.TryPlace(Base(2, 0.004f), out _, out var lifted);

        Assert.Equal(2, initial.Length);
        Assert.False(placed);
        Assert.Empty(lifted);
        Assert.Equal(initial[0].TopUp + BaggingZonePacker.StackGapMeters, initial[1].BaseUp);
    }

    [Fact]
    public void MangaCanSlideUnderBaggedGoodsOnADoujin()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec[] order =
        [
            Flat(0, 0.08f, 0.12f, 0.02f),
            Base(1, 0.004f),
            Flat(2, 0.08f, 0.12f, 0.02f),
            Flat(3, 0.128f, 0.182f, 0.016f),
        ];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement doujin = Assert.Single(placed, static p => p.LineIndex == 1);
        CounterPlacement manga = Assert.Single(placed, static p => p.LineIndex == 3);
        Assert.Equal(doujin.TopUp + BaggingZonePacker.StackGapMeters, manga.BaseUp);
        Assert.All(
            placed.Where(static p => p.LineIndex is 0 or 2),
            p => Assert.True(p.BaseUp > manga.TopUp)
        );
        AssertShippingClearances(placed);
    }

    [Fact]
    public void BaggingFullReturnsNoSlotAndPreservesTheFirstBox()
    {
        var tight = new CounterZoneBounds(0f, 0.17f, 0f, 0.09f);
        var packer = new BaggingZonePacker(tight);
        CounterItemSpec first = Box(0, 0.158f, 0.084f, 0.096f);
        CounterItemSpec second = Box(1, 0.158f, 0.084f, 0.096f);

        CounterPlacement?[] plan = new[] { first, second, Flat(2, 0.08f, 0.06f, 0.02f) }
            .Select(item => Place(packer, item))
            .ToArray();

        Assert.Collection(
            plan,
            static p => Assert.Equal(0f, p!.Value.BaseUp),
            Assert.Null,
            Assert.Null
        );
    }

    [Theory]
    [InlineData(0.004f)]
    [InlineData(0.12f)]
    public void DoujinThenMagazineStacksInsideShippingBaggingZone(float firstHeight)
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec[] order = [Base(0, firstHeight), Magazine(1)];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement doujin = Assert.Single(placed, static p => p.LineIndex == 0);
        CounterPlacement magazine = Assert.Single(placed, static p => p.LineIndex == 1);
        Assert.Equal(0f, doujin.BaseUp);
        Assert.Equal(
            doujin.TopUp + BaggingZonePacker.StackGapMeters,
            magazine.BaseUp,
            precision: 5
        );
        AssertShippingClearances(placed);
    }

    [Fact]
    public void MagazineThenDoujinStacksInsideShippingBaggingZone()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec[] order = [Magazine(0), Base(1, 0.004f)];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement magazine = Assert.Single(placed, static p => p.LineIndex == 0);
        CounterPlacement doujin = Assert.Single(placed, static p => p.LineIndex == 1);
        Assert.Equal(0f, magazine.BaseUp);
        Assert.Equal(
            magazine.TopUp + BaggingZonePacker.StackGapMeters,
            doujin.BaseUp,
            precision: 5
        );
        AssertShippingClearances(placed);
    }

    [Fact]
    public void DoujinAndMagazineMixedWithSmallItemsStayVisibleInShippingBaggingZone()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec[] order =
        [
            Base(0, 0.004f),
            Magazine(1),
            Flat(2, 0.08f, 0.12f, 0.02f),
            Flat(3, 0.128f, 0.182f, 0.016f),
        ];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement doujin = Assert.Single(placed, static p => p.LineIndex == 0);
        CounterPlacement magazine = Assert.Single(placed, static p => p.LineIndex == 1);
        Assert.Equal(0f, doujin.BaseUp);
        Assert.Equal(
            doujin.TopUp + BaggingZonePacker.StackGapMeters,
            magazine.BaseUp,
            precision: 5
        );
        Assert.All(
            placed.Where(static p => p.LineIndex is 2 or 3),
            p => Assert.True(p.BaseUp >= magazine.TopUp)
        );
        AssertShippingClearances(placed);
    }

    [Fact]
    public void LargerFlatBaseCornerAlignsAwayFromZoneEdgeAndKeepOut()
    {
        var backKeepOut = new CounterZoneBounds(Bagging.MinX, Bagging.MaxX, Bagging.MinY, -0.05f);
        var packer = new BaggingZonePacker(Bagging, backKeepOut);
        CounterItemSpec[] order = [Base(0, 0.004f), Magazine(1)];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement doujin = Assert.Single(placed, static p => p.LineIndex == 0);
        CounterPlacement magazine = Assert.Single(placed, static p => p.LineIndex == 1);
        Assert.Equal(0f, doujin.BaseUp);
        Assert.Equal(
            doujin.TopUp + BaggingZonePacker.StackGapMeters,
            magazine.BaseUp,
            precision: 5
        );
        Assert.All(placed, static p => Assert.True(Bagging.Contains(p.Footprint)));
        Assert.All(placed, p => Assert.False(Overlap2D(backKeepOut, p.Footprint)));
        Assert.Empty(Intersections(placed));
    }

    [Theory]
    [InlineData(0, 1, 2, false)]
    [InlineData(0, 2, 1, false)]
    [InlineData(1, 0, 2, false)]
    [InlineData(1, 2, 0, false)]
    [InlineData(2, 0, 1, false)]
    [InlineData(2, 1, 0, false)]
    [InlineData(0, 1, 2, true)]
    [InlineData(0, 2, 1, true)]
    [InlineData(1, 0, 2, true)]
    [InlineData(1, 2, 0, true)]
    [InlineData(2, 0, 1, true)]
    [InlineData(2, 1, 0, true)]
    public void GoodsThenBookThenTapestryStaysVisibleForAllLinePermutations(
        int goodsLine,
        int bookLine,
        int rollLine,
        bool useMagazine
    )
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        CounterItemSpec book = CheckoutBook(bookLine, useMagazine);
        CounterItemSpec[] order =
        [
            Flat(goodsLine, 0.078f, 0.178f, 0.020f),
            book,
            CounterItemSpec.RolledTapestry(rollLine),
        ];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement placedBook = Assert.Single(placed, p => p.LineIndex == bookLine);
        CounterPlacement placedRoll = Assert.Single(placed, p => p.LineIndex == rollLine);
        Assert.Equal(0f, placedBook.BaseUp);
        Assert.True(placedRoll.BaseUp >= placedBook.TopUp);
        AssertShippingClearances(placed);
    }

    [Fact]
    public void RotatedRollFindsTransverseSlotBetweenOccupiedItemAndKeepOut()
    {
        var wideZone = new CounterZoneBounds(0f, 0.40f, 0f, 0.22f);
        var topKeepOut = new CounterZoneBounds(0.268f, 0.40f, 0.145f, 0.22f);
        var packer = new BaggingZonePacker(wideZone, topKeepOut);
        CounterItemSpec[] order =
        [
            new CounterItemSpec(0, CounterItemKind.FlatBase, 0.259f, 0.1844f, 0.004f),
            Flat(1, 0.178f, 0.078f, 0.020f),
            CounterItemSpec.RolledTapestry(2),
        ];

        CounterPlacement[] placed = Pack(packer, order);

        Assert.Equal(order.Length, placed.Length);
        CounterPlacement roll = Assert.Single(placed, static p => p.LineIndex == 2);
        Assert.Equal(90f, roll.YawDeg);
        Assert.All(placed, p => Assert.True(wideZone.Contains(p.Footprint)));
        Assert.All(placed, p => Assert.False(Overlap2D(topKeepOut, p.Footprint)));
        Assert.Empty(Intersections(placed));
    }

    [Theory]
    [InlineData(0, 1, false, true)]
    [InlineData(1, 0, false, true)]
    [InlineData(0, 1, false, false)]
    [InlineData(1, 0, false, false)]
    [InlineData(0, 1, true, true)]
    [InlineData(1, 0, true, true)]
    [InlineData(0, 1, true, false)]
    [InlineData(1, 0, true, false)]
    public void TcgBoxAndLargeBookStayVisibleInBothScanOrdersWithoutMovingEarlierItems(
        int boxLine,
        int bookLine,
        bool useMagazine,
        bool scanBoxFirst
    )
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        var (first, second, firstPendingBases) = BoxAndBookScanOrder(
            TcgBox(boxLine),
            CheckoutBook(bookLine, useMagazine),
            scanBoxFirst
        );

        bool firstPlaced = packer.TryPlace(
            first,
            out CounterPlacement firstSlot,
            out var firstLifted,
            firstPendingBases
        );
        bool secondPlaced = packer.TryPlace(
            second,
            out CounterPlacement secondSlot,
            out var secondLifted,
            pendingLargeFlatCount: 0
        );

        Assert.True(firstPlaced);
        Assert.True(secondPlaced);
        Assert.Empty(firstLifted);
        Assert.Empty(secondLifted);
        Assert.Equal(0f, firstSlot.BaseUp);
        Assert.Equal(0f, secondSlot.BaseUp);
        CounterPlacement boxSlot = Assert.Single(
            new[] { firstSlot, secondSlot },
            slot => slot.LineIndex == boxLine
        );
        Assert.True(boxSlot.OnEnd);
        AssertShippingClearances([firstSlot, secondSlot]);
    }

    [Fact]
    public void TcgBoxFallsBackToFloorWhenReservedNookBesideStandIsOccupied()
    {
        var packer = new BaggingZonePacker(Bagging, BagStand);
        bool firstPlaced = packer.TryPlace(
            TcgBox(0),
            out CounterPlacement firstBox,
            out _,
            pendingLargeFlatCount: 1
        );

        bool secondPlaced = packer.TryPlace(
            TcgBox(1),
            out CounterPlacement secondBox,
            out var lifted,
            pendingLargeFlatCount: 1
        );

        Assert.True(firstPlaced);
        Assert.True(secondPlaced);
        Assert.Empty(lifted);
        Assert.True(firstBox.OnEnd);
        Assert.False(secondBox.OnEnd);
        AssertShippingClearances([firstBox, secondBox]);
    }

    [Theory]
    [InlineData(0, 1, 0f, 0f)]
    [InlineData(1, 0, 0f, 0f)]
    [InlineData(0, 1, 0f, -0.09f)]
    [InlineData(1, 0, 0f, -0.09f)]
    public void ScanningFigureNextToTcgBoxClearsEverySixtyHzFrameInBothLineOrders(
        int figureLine,
        int boxLine,
        float figurePivotX,
        float figurePivotY
    )
    {
        CounterItemSpec figure = Box(figureLine, 0.220f, 0.180f, 0.320f);
        CounterItemSpec box = TcgBox(boxLine);
        IReadOnlyList<CounterPlacement> initial = CounterLayoutPlanner.PlanUnscanned(
            [figure, box],
            Counter
        );
        CounterPlacement figureStart = initial.Single(p => p.LineIndex == figureLine);
        CounterPlacement boxStart = initial.Single(p => p.LineIndex == boxLine);
        var packer = new BaggingZonePacker(Bagging, BagStand);
        packer.TryPlace(figure, out CounterPlacement figureEnd, out _);
        CounterPlacement boxReflowEnd = CounterLayoutPlanner.PlanUnscanned([box], Counter).Single();

        CounterFlightPlan figureFlight = CounterFlightPlanner.PlanScanFlight(
            figureStart,
            figureEnd,
            [boxStart]
        );
        var boxReflow = new CounterFlightLeg(
            boxStart,
            boxReflowEnd,
            Duration: 0.22f,
            Delay: figureFlight.ReflowDelay,
            Lift: 0.04f
        );
        int collidingFrames = CountSixtyHzCollisions(
            figureFlight,
            boxReflow,
            (figurePivotX, figurePivotY),
            (0f, -0.042f)
        );

        Assert.True(figureFlight.HasWaypoint);
        Assert.True(figureFlight.ReflowDelay >= figureFlight.TotalDuration);
        Assert.Equal(0, collidingFrames);
    }

    [Fact]
    public void ScanningTcgBoxWhenUnobstructedUsesDirectFlightWithoutCollision()
    {
        CounterItemSpec figure = Box(0, 0.220f, 0.180f, 0.320f);
        CounterItemSpec box = TcgBox(1);
        IReadOnlyList<CounterPlacement> initial = CounterLayoutPlanner.PlanUnscanned(
            [figure, box],
            Counter
        );
        CounterPlacement figureStart = initial.Single(static p => p.LineIndex == 0);
        CounterPlacement boxStart = initial.Single(static p => p.LineIndex == 1);
        var packer = new BaggingZonePacker(Bagging, BagStand);
        packer.TryPlace(box, out CounterPlacement boxEnd, out _);
        var figureStay = new CounterFlightLeg(
            figureStart,
            figureStart,
            Duration: 0.22f,
            Delay: 0.32f,
            Lift: 0f
        );

        CounterFlightPlan boxFlight = CounterFlightPlanner.PlanScanFlight(
            boxStart,
            boxEnd,
            [figureStart]
        );
        int collidingFrames = CountSixtyHzCollisions(boxFlight, figureStay, default, default);

        Assert.False(boxFlight.HasWaypoint);
        Assert.Equal(0, collidingFrames);
    }

    [Theory]
    [InlineData(0, 1, 0.35f, false)]
    [InlineData(1, 0, 0.35f, false)]
    [InlineData(0, 1, 0.60f, false)]
    [InlineData(1, 0, 0.60f, false)]
    [InlineData(0, 1, 0.35f, true)]
    [InlineData(1, 0, 0.35f, true)]
    [InlineData(0, 1, 0.60f, true)]
    [InlineData(1, 0, 0.60f, true)]
    public void ScanningFigureThenTcgBoxHasZeroSnapAndZeroOverlapAtSixtyHz(
        int figureLine,
        int boxLine,
        float secondScanTime,
        bool bottomFrontPivot
    )
    {
        CounterItemSpec figure = Box(figureLine, 0.220f, 0.180f, 0.320f);
        CounterItemSpec box = TcgBox(boxLine);

        TwoScanReplayResult replay = ReplayFigureThenTcgBox(
            figure,
            box,
            secondScanTime,
            bottomFrontPivot
        );

        Assert.True(
            replay.SnapJumpMeters < 0.001f,
            $"Expected zero snap jump at second scan ({secondScanTime:F2}s), observed {replay.SnapJumpMeters * 1000f:F1} mm."
        );
        Assert.Equal(0, replay.AabbCollidingFrames);
        Assert.Equal(0, replay.Oriented3DCollidingFrames);
    }

    private static readonly CounterZoneBounds Bagging = CounterZoneBounds.Bagging;

    private static readonly CounterZoneBounds BagStand = new(0.6208f, 0.8185f, 0.1580f, 0.3008f);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct TwoScanReplayResult(
        float SnapJumpMeters,
        int AabbCollidingFrames,
        int Oriented3DCollidingFrames
    );

    private static TwoScanReplayResult ReplayFigureThenTcgBox(
        CounterItemSpec figure,
        CounterItemSpec box,
        float secondScanTime,
        bool bottomFrontPivot
    )
    {
        IReadOnlyList<CounterPlacement> initial = CounterLayoutPlanner.PlanUnscanned(
            [figure, box],
            Counter
        );
        CounterPlacement figureStart = initial.Single(p => p.LineIndex == figure.LineIndex);
        CounterPlacement boxStart = initial.Single(p => p.LineIndex == box.LineIndex);
        var packer = new BaggingZonePacker(Bagging, BagStand);
        Assert.True(packer.TryPlace(figure, out CounterPlacement figureEnd, out _));
        CounterPlacement boxReflowEnd = CounterLayoutPlanner.PlanUnscanned([box], Counter).Single();

        CounterFlightPlan figureFlight = CounterFlightPlanner.PlanScanFlight(
            figureStart,
            figureEnd,
            [boxStart]
        );
        var boxReflow = new CounterFlightLeg(
            boxStart,
            boxReflowEnd,
            Duration: 0.22f,
            Delay: figureFlight.ReflowDelay,
            Lift: 0.04f
        );

        CounterPlacement boxDisplayedAtScanTwo = SampleDisplayedPlacement(
            boxReflow,
            secondScanTime
        );
        Assert.True(packer.TryPlace(box, out CounterPlacement boxEnd, out _));
        CounterFlightPlan boxFlight = CounterFlightPlanner.PlanScanFlight(
            boxDisplayedAtScanTwo,
            boxEnd,
            [figureEnd]
        );

        (float X, float Y) figurePivot2D = bottomFrontPivot ? (0f, -figure.Depth * 0.5f) : default;
        (float X, float Y) boxPivot2D = bottomFrontPivot ? (0f, -box.Depth * 0.5f) : default;
        var figureLocalCenter = bottomFrontPivot
            ? new System.Numerics.Vector3(0f, figure.Height * 0.5f, -figure.Depth * 0.5f)
            : System.Numerics.Vector3.Zero;
        var boxLocalCenter = bottomFrontPivot
            ? new System.Numerics.Vector3(0f, box.Height * 0.5f, -box.Depth * 0.5f)
            : System.Numerics.Vector3.Zero;

        CounterBox3D boxBeforeScanTwo = CounterFlightPlanner.SampleLeg(
            boxReflow,
            secondScanTime,
            boxPivot2D
        );
        CounterBox3D boxAtScanTwo = CounterFlightPlanner.SamplePlan(boxFlight, 0f, boxPivot2D);
        float snapJump = DistanceBetweenCenters(boxBeforeScanTwo, boxAtScanTwo);

        var figureTrack = (figureFlight, figure, figurePivot2D, figureLocalCenter);
        var boxTrack = (boxFlight, box, boxPivot2D, boxLocalCenter);
        var (aabbHits, orientedHits) = CountReplayCollisions(
            figureTrack,
            boxTrack,
            boxReflow,
            secondScanTime
        );
        return new TwoScanReplayResult(snapJump, aabbHits, orientedHits);
    }

    private static (int Aabb, int Oriented) CountReplayCollisions(
        (
            CounterFlightPlan Flight,
            CounterItemSpec Spec,
            (float X, float Y) Pivot,
            System.Numerics.Vector3 Centre
        ) figure,
        (
            CounterFlightPlan Flight,
            CounterItemSpec Spec,
            (float X, float Y) Pivot,
            System.Numerics.Vector3 Centre
        ) box,
        CounterFlightLeg boxReflow,
        float secondScanTime
    )
    {
        float endTime = MathF.Max(
            figure.Flight.TotalDuration,
            secondScanTime + box.Flight.TotalDuration
        );
        int frames = (int)MathF.Ceiling(endTime * 60f);
        int aabbHits = 0;
        int orientedHits = 0;
        for (int frame = 0; frame <= frames; frame++)
        {
            float t = frame / 60f;
            CounterBox3D figAabb = CounterFlightPlanner.SamplePlan(figure.Flight, t, figure.Pivot);
            CounterBox3D boxAabb =
                t < secondScanTime
                    ? CounterFlightPlanner.SampleLeg(boxReflow, t, box.Pivot)
                    : CounterFlightPlanner.SamplePlan(box.Flight, t - secondScanTime, box.Pivot);
            if (figAabb.Intersects(boxAabb))
            {
                aabbHits++;
            }

            OrientedBox3D figObb = SampleOrientedPlan(figure.Flight, t, figure.Spec, figure.Centre);
            OrientedBox3D boxObb =
                t < secondScanTime
                    ? SampleOrientedLeg(boxReflow, t, box.Spec, box.Centre)
                    : SampleOrientedPlan(box.Flight, t - secondScanTime, box.Spec, box.Centre);
            if (figObb.Intersects(boxObb))
            {
                orientedHits++;
            }
        }

        return (aabbHits, orientedHits);
    }

    private static CounterPlacement SampleDisplayedPlacement(CounterFlightLeg leg, float time)
    {
        if (time <= leg.Delay)
        {
            return leg.From;
        }

        if (time >= leg.Delay + leg.Duration)
        {
            return leg.To;
        }

        float num = (time - leg.Delay) / leg.Duration;
        float inv = 1f - num;
        float eased = 1f - inv * inv * inv;
        float arc = leg.Lift * 4f * num * (1f - num);
        float x = leg.From.CenterX + (leg.To.CenterX - leg.From.CenterX) * eased;
        float y = leg.From.CenterY + (leg.To.CenterY - leg.From.CenterY) * eased;
        float baseUp = leg.From.BaseUp + (leg.To.BaseUp - leg.From.BaseUp) * eased + arc;
        float deltaYaw = (leg.To.YawDeg - leg.From.YawDeg) % 360f;
        if (deltaYaw > 180f)
        {
            deltaYaw -= 360f;
        }
        else if (deltaYaw < -180f)
        {
            deltaYaw += 360f;
        }

        return CounterPlacement.FromPose(
            new CounterItemSpec(
                leg.From.LineIndex,
                leg.From.Upright ? CounterItemKind.UprightBox : CounterItemKind.FlatStackable,
                leg.From.FootprintW,
                leg.From.FootprintD,
                leg.From.Height,
                CanStandOnEnd: true
            ),
            x,
            y,
            baseUp,
            leg.From.YawDeg + deltaYaw * eased,
            leg.From.OnEnd
        );
    }

    private static float DistanceBetweenCenters(CounterBox3D a, CounterBox3D b)
    {
        float dx = (a.MinX + a.MaxX - b.MinX - b.MaxX) * 0.5f;
        float dy = (a.MinY + a.MaxY - b.MinY - b.MaxY) * 0.5f;
        float du = (a.MinUp + a.MaxUp - b.MinUp - b.MaxUp) * 0.5f;
        return MathF.Sqrt(dx * dx + dy * dy + du * du);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct OrientedBox3D(
        System.Numerics.Vector3 Center,
        System.Numerics.Vector3 AxisX,
        System.Numerics.Vector3 AxisY,
        System.Numerics.Vector3 AxisZ,
        System.Numerics.Vector3 HalfExtents
    )
    {
        internal bool Intersects(OrientedBox3D other, float epsilon = 0.0001f)
        {
            Span<System.Numerics.Vector3> aAxes = [AxisX, AxisY, AxisZ];
            Span<System.Numerics.Vector3> bAxes = [other.AxisX, other.AxisY, other.AxisZ];
            System.Numerics.Vector3 delta = other.Center - Center;
            for (int i = 0; i < 3; i++)
            {
                if (SeparatedOnAxis(aAxes[i], delta, this, other, epsilon))
                {
                    return false;
                }

                if (SeparatedOnAxis(bAxes[i], delta, this, other, epsilon))
                {
                    return false;
                }
            }

            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    System.Numerics.Vector3 cross = System.Numerics.Vector3.Cross(
                        aAxes[i],
                        bAxes[j]
                    );
                    if (
                        cross.LengthSquared() > 1e-8f
                        && SeparatedOnAxis(
                            System.Numerics.Vector3.Normalize(cross),
                            delta,
                            this,
                            other,
                            epsilon
                        )
                    )
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool SeparatedOnAxis(
            System.Numerics.Vector3 axis,
            System.Numerics.Vector3 delta,
            OrientedBox3D a,
            OrientedBox3D b,
            float epsilon
        )
        {
            float dist = MathF.Abs(System.Numerics.Vector3.Dot(delta, axis));
            float ra = Project(a, axis);
            float rb = Project(b, axis);
            return dist >= ra + rb - epsilon;
        }

        private static float Project(OrientedBox3D box, System.Numerics.Vector3 axis) =>
            MathF.Abs(System.Numerics.Vector3.Dot(box.AxisX, axis)) * box.HalfExtents.X
            + MathF.Abs(System.Numerics.Vector3.Dot(box.AxisY, axis)) * box.HalfExtents.Y
            + MathF.Abs(System.Numerics.Vector3.Dot(box.AxisZ, axis)) * box.HalfExtents.Z;
    }

    private static OrientedBox3D SampleOrientedPlan(
        CounterFlightPlan plan,
        float time,
        CounterItemSpec spec,
        System.Numerics.Vector3 localCenter
    ) =>
        plan.SecondLeg is { } second && time >= second.Delay
            ? SampleOrientedLeg(second, time, spec, localCenter)
            : SampleOrientedLeg(plan.FirstLeg, time, spec, localCenter);

    private static OrientedBox3D SampleOrientedLeg(
        CounterFlightLeg leg,
        float time,
        CounterItemSpec spec,
        System.Numerics.Vector3 localCenter
    )
    {
        (System.Numerics.Vector3 pos0, System.Numerics.Quaternion rot0) = ShippingWorldPose(
            leg.From,
            localCenter
        );
        (System.Numerics.Vector3 pos1, System.Numerics.Quaternion rot1) = ShippingWorldPose(
            leg.To,
            localCenter
        );
        System.Numerics.Vector3 pos;
        System.Numerics.Quaternion rot;
        if (time <= leg.Delay)
        {
            (pos, rot) = (pos0, rot0);
        }
        else if (time >= leg.Delay + leg.Duration)
        {
            (pos, rot) = (pos1, rot1);
        }
        else
        {
            float num = (time - leg.Delay) / leg.Duration;
            float inv = 1f - num;
            float eased = 1f - inv * inv * inv;
            float arc = leg.Lift * 4f * num * (1f - num);
            pos =
                System.Numerics.Vector3.Lerp(pos0, pos1, eased)
                + new System.Numerics.Vector3(0f, arc, 0f);
            rot = System.Numerics.Quaternion.Slerp(rot0, rot1, eased);
        }

        System.Numerics.Vector3 worldCenter =
            pos + System.Numerics.Vector3.Transform(localCenter, rot);
        var half = new System.Numerics.Vector3(
            spec.Width * 0.5f,
            spec.Height * 0.5f,
            spec.Depth * 0.5f
        );
        return new OrientedBox3D(
            worldCenter,
            System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, rot),
            System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, rot),
            System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, rot),
            half
        );
    }

    private static (
        System.Numerics.Vector3 Position,
        System.Numerics.Quaternion Rotation
    ) ShippingWorldPose(CounterPlacement placement, System.Numerics.Vector3 localCenter)
    {
        const float degToRad = MathF.PI / 180f;
        var yaw = System.Numerics.Quaternion.CreateFromAxisAngle(
            System.Numerics.Vector3.UnitY,
            placement.YawDeg * degToRad
        );
        var upright = placement.Upright
            ? System.Numerics.Quaternion.CreateFromAxisAngle(
                System.Numerics.Vector3.UnitY,
                MathF.PI
            )
            : System.Numerics.Quaternion.CreateFromAxisAngle(
                System.Numerics.Vector3.UnitX,
                MathF.PI * 0.5f
            );
        var rot = yaw * upright;
        if (placement.OnEnd)
        {
            rot *= System.Numerics.Quaternion.CreateFromAxisAngle(
                System.Numerics.Vector3.UnitZ,
                MathF.PI * 0.5f
            );
        }

        var center = new System.Numerics.Vector3(
            placement.CenterX,
            placement.BaseUp + placement.Height * 0.5f,
            placement.CenterY
        );
        return (center - System.Numerics.Vector3.Transform(localCenter, rot), rot);
    }

    private static int CountSixtyHzCollisions(
        CounterFlightPlan scannedFlight,
        CounterFlightLeg reflowLeg,
        (float X, float Y) scannedPivot,
        (float X, float Y) reflowPivot
    )
    {
        float endTime = MathF.Max(
            scannedFlight.TotalDuration,
            reflowLeg.Delay + reflowLeg.Duration
        );
        int frames = (int)MathF.Ceiling(endTime * 60f);
        int hits = 0;
        for (int frame = 0; frame <= frames; frame++)
        {
            float t = frame / 60f;
            CounterBox3D scannedBox = CounterFlightPlanner.SamplePlan(
                scannedFlight,
                t,
                scannedPivot
            );
            CounterBox3D reflowBox = CounterFlightPlanner.SampleLeg(reflowLeg, t, reflowPivot);
            if (scannedBox.Intersects(reflowBox))
            {
                hits++;
            }
        }

        return hits;
    }

    private static CounterPlacement? Place(BaggingZonePacker packer, CounterItemSpec item) =>
        packer.TryPlace(item, out CounterPlacement placement, out _) ? placement : null;

    private static CounterPlacement[] Pack(
        BaggingZonePacker packer,
        IReadOnlyList<CounterItemSpec> items
    )
    {
        var placements = new Dictionary<int, CounterPlacement>();
        foreach (CounterItemSpec item in items)
        {
            if (packer.TryPlace(item, out CounterPlacement placement, out var lifted))
            {
                placements.Add(item.LineIndex, placement);
                foreach (CounterPlacement moved in lifted)
                {
                    placements[moved.LineIndex] = moved;
                }
            }
        }
        return placements.Values.ToArray();
    }

    private static void AssertShippingClearances(CounterPlacement[] placements)
    {
        Assert.All(placements, static p => Assert.True(Bagging.Contains(p.Footprint)));
        Assert.All(placements, static p => Assert.False(Overlap2D(BagStand, p.Footprint)));
        Assert.Empty(Intersections(placements));
    }

    private static CounterItemSpec Magazine(int line, float height = 0.008f) =>
        new(line, CounterItemKind.FlatBase, 0.1844f, 0.2590f, height);

    private static CounterItemSpec CheckoutBook(int line, bool useMagazine) =>
        Magazine(line, useMagazine ? 0.008f : 0.004f);

    private static CounterItemSpec OpeningStackItem(bool startsWithTapestry) =>
        startsWithTapestry ? CounterItemSpec.RolledTapestry(0) : Flat(0, 0.08f, 0.12f, 0.02f);

    private static float SupportingTop(
        bool startsWithTapestry,
        CounterPlacement book,
        CounterPlacement upper
    ) => startsWithTapestry ? book.TopUp : upper.TopUp;

    private static (
        CounterItemSpec First,
        CounterItemSpec Second,
        int PendingBases
    ) BoxAndBookScanOrder(CounterItemSpec box, CounterItemSpec book, bool scanBoxFirst) =>
        scanBoxFirst ? (box, book, 1) : (book, box, 0);
}
