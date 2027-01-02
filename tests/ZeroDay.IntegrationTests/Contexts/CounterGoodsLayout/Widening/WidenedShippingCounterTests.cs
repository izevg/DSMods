using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;
using static DojinshiShop.ZeroDay.IntegrationTests.CounterIntegrationFixtures;
using Numerics = System.Numerics;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class WidenedShippingCounterTests(ITestOutputHelper output)
{
    private static readonly ProductFormat[] MixedFormats =
    [
        ProductFormat.Figure,
        ProductFormat.DakimakuraPack,
        ProductFormat.Game,
        ProductFormat.Manga,
        ProductFormat.Manga,
        ProductFormat.Doujin,
        ProductFormat.Doujin,
        ProductFormat.Tapestry,
    ];

    [Fact]
    public void ScanIntoAnOccupiedSlotWaitsForTheFigureToClear()
    {
        using var checkout = CreateAstraReserveBasket();
        SettleAstraReserveBasket(checkout);
        checkout.Scan(1);
        AssertClearAstraFrames(checkout, 120);
        checkout.AssertAstraBasketFlush();
    }

    [Fact]
    public void RapidScansRevealTheReservedGameAndSettleTheFigures()
    {
        using var checkout = CreateAstraReserveBasket();
        SettleAstraReserveBasket(checkout);
        checkout.Scan(2);
        AssertClearAstraFrames(checkout, 18); // 300 ms at 60 Hz.
        checkout.Scan(4);
        AssertClearAstraFrames(checkout, 120);
        checkout.AssertAstraBasketFlush();
    }

    private static Checkout CreateAstraReserveBasket()
    {
        CounterItemSpec[] measured = WidenedShippingCounter.MixedBasket();
        return new Checkout(
            [
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Game,
                ProductFormat.DakimakuraPack,
            ],
            [measured[0], measured[0], measured[0], measured[2], measured[1]]
        );
    }

    private static void SettleAstraReserveBasket(Checkout checkout)
    {
        Assert.Equal(42, checkout.Surface.Obstacles.Count);
        checkout.Begin();
        checkout.Settle();
        checkout.AssertSettled(expected: 4);
        Assert.Equal(-13f, checkout.RestPosition(3).y);
    }

    private static void AssertClearAstraFrames(Checkout checkout, int frames)
    {
        checkout.AssertMotionFrame(0, "Astra reserve replay", allowStackContact: false);
        for (int frame = 1; frame <= frames; frame++)
        {
            checkout.AdvanceFrame();
            checkout.AssertMotionFrame(frame, "Astra reserve replay", allowStackContact: false);
        }
    }

    private const string BasketFormats = "FKGMNDE";

    private static RegisterLayout[] Views =>
        [RegisterLayout.CounterView, RegisterLayout.CustomerView];

    public static TheoryData<string, string, int[], bool> CheckoutReplays
    {
        get
        {
            var data = new TheoryData<string, string, int[], bool>();
            foreach (
                var (basket, scans, frames) in new (string Basket, string Scans, int Frames)[]
                {
                    ("FFFGK", "1", 0),
                    ("FFFGK", "24", 18),
                    ("FFKGG", "034", 6),
                    ("FFKMN", "12", 18),
                    ("FFFMN", "310", 120),
                    ("FKGMD", "34", 120),
                    ("FKDE", "03", 12),
                    ("FKDE", "02", 6),
                    ("FKMNDE", "0523", 12),
                    ("FKMNDE", "052143", 12),
                    ("FGKMN", "04", 18),
                    ("FKMND", "403", 12),
                    ("FFKMN", "14", 24),
                    ("FKMNDE", "103", 24),
                    ("FKDE", "03", 14),
                    ("FKMDE", "214", 18),
                    ("FFFGK", "2104", 8),
                    ("DKEFK", "32", 8),
                    ("DFDG", "10", 14),
                    ("DFDG", "10", 120),
                }
            )
            {
                int[] scanFrames = Enumerable
                    .Range(0, scans.Length)
                    .Select(i => i * frames)
                    .ToArray();
                data.Add(basket, scans, scanFrames, false);
                data.Add(basket, scans, scanFrames, true);
            }

            data.Add("FGMMNM", "045213", [0, 12, 24, 36, 48, 82], false);
            data.Add("FGMMNM", "045213", [0, 12, 24, 36, 48, 82], true);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(CheckoutReplays))]
    public void AstraCheckoutReplaysStayClear(
        string basket,
        string scans,
        int[] scanFrames,
        bool customerView
    )
    {
        using var handoff = new ShippingScanHandoff();
        RegisterLayout layout = customerView
            ? RegisterLayout.CustomerView
            : RegisterLayout.CounterView;
        using var checkout = CreateMeasuredCheckout(basket, layout);
        Assert.Equal(42, checkout.Surface.Obstacles.Count);
        checkout.Begin();
        int frame = -120;
        string scenario = $"{basket}/{scans}/[{string.Join(",", scanFrames)}] {layout.id}";
        checkout.AssertMotionFrame(frame, scenario);
        AdvanceInvariantFrames(checkout, ref frame, 120, scenario);
        for (int i = 0; i < scans.Length; i++)
        {
            AdvanceInvariantFrames(checkout, ref frame, scanFrames[i] - frame, scenario);
            int line = scans[i] - '0';
            Assert.True(checkout.IsSelectable(line), $"{scenario}: line {line} at frame {frame}.");
            checkout.ScanWithBaggingHandoff(line, handoff);
            checkout.AssertMotionFrame(frame, scenario);
        }

        AdvanceInvariantFrames(checkout, ref frame, 180, scenario);
        checkout.AssertSupportedRest(basket.Length);
        output.WriteLine($"{scenario} passed through frame {frame}.");
    }

    [Theory]
    [InlineData("FKDE")]
    [InlineData("FFFGK")]
    [InlineData("FFKGG")]
    [InlineData("FGKMN")]
    [InlineData("FFKMN")]
    [InlineData("FFFMN")]
    [InlineData("FKGMD")]
    [InlineData("FKMND")]
    [InlineData("FKMDE")]
    [InlineData("FKMNDE")]
    public void MixedBasketsStayClearAndSupportedAcrossScanCadences(string basket)
    {
        using var handoff = new ShippingScanHandoff();
        int samples = 0;
        foreach (RegisterLayout layout in Views)
        {
            foreach (int gap in new[] { 6, 12, 14, 18, 24, 120 })
            {
                for (int first = 0; first < basket.Length; first++)
                {
                    samples += SweepScanOrder(basket, layout, gap, first, handoff);
                }
            }
        }

        output.WriteLine($"{basket} passed {samples} frame samples.");
    }

    private static int SweepScanOrder(
        string basket,
        RegisterLayout layout,
        int gap,
        int first,
        ShippingScanHandoff handoff
    )
    {
        using var checkout = CreateMeasuredCheckout(basket, layout);
        string scenario = $"{basket}, {layout.id}, gap {gap}, priority {first}";
        checkout.Begin();
        int frame = -120;
        checkout.AssertMotionFrame(frame, scenario);
        AdvanceInvariantFrames(checkout, ref frame, 120, scenario);
        int[] priority = Enumerable
            .Range(0, basket.Length)
            .Select(offset => (first + offset) % basket.Length)
            .ToArray();
        string scans = "";
        while (scans.Length < basket.Length)
        {
            int index = Array.FindIndex(priority, checkout.IsSelectable);
            if (index < 0)
            {
                AdvanceInvariantFrames(checkout, ref frame, 1, $"{scenario}, scanned {scans}");
                Assert.True(
                    frame < 1200,
                    $"{scenario}: no eligible line after {scans}. {checkout.DumpPoses()}"
                );
                continue;
            }

            int line = priority[index];
            scans += (char)('0' + line);
            checkout.ScanWithBaggingHandoff(line, handoff);
            string trace = $"{scenario}, scanned {scans}";
            checkout.AssertMotionFrame(frame, trace);
            AdvanceInvariantFrames(
                checkout,
                ref frame,
                scans.Length == basket.Length ? 180 : gap,
                trace
            );
        }

        checkout.AssertSupportedRest(checkout.VisibleCount);
        return frame + 121 + scans.Length;
    }

    [Fact]
    public void ScanBudgetExhaustionDoesNotStrandReserveItemsUnderCounter()
    {
        using var handoff = new ShippingScanHandoff();
        using var checkout = CreateMeasuredCheckout("KGDKFF", RegisterLayout.CounterView);
        checkout.Begin();
        int frame = -120;
        const string scenario = "KGDKFF/204/120 CounterView";
        checkout.AssertMotionFrame(frame, scenario);
        AdvanceInvariantFrames(checkout, ref frame, 120, scenario);

        foreach (int line in new[] { 2, 0, 4 })
        {
            Assert.True(checkout.IsSelectable(line), $"{scenario}: line {line} at frame {frame}.");
            checkout.ScanWithBaggingHandoff(line, handoff);
            int evals = checkout.LastScanEvaluations;
            output.WriteLine($"Scan {line}: {evals} evaluations");
            Assert.InRange(evals, 1, 16384);
            checkout.AssertMotionFrame(frame, scenario);
            AdvanceInvariantFrames(checkout, ref frame, 120, scenario);
        }

        Assert.True(checkout.IsSelectable(1), $"Line 1 stranded: {checkout.DumpPoses()}");
        Assert.True(checkout.IsSelectable(3), $"Line 3 stranded: {checkout.DumpPoses()}");
        Assert.True(checkout.IsSelectable(5), $"Line 5 stranded: {checkout.DumpPoses()}");
        Assert.Equal(6, checkout.VisibleCount);
        checkout.AssertSupportedRest(6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReentrantNestedScanDuringSecondGoOnFmmPreservesSlotAndPlacesLineTwo(bool afterGo)
    {
        using var handoff = new ShippingScanHandoff();
        using var checkout = CreateMeasuredCheckout("FMM", RegisterLayout.CounterView);
        checkout.Begin();
        checkout.Settle();

        int goCount = 0;
        bool nestedRan = false;
        if (afterGo)
        {
            checkout.OnAfterMoveGo(_ =>
            {
                if (++goCount == 2 && !nestedRan)
                {
                    nestedRan = true;
                    checkout.ScanWithBaggingHandoff(1, handoff);
                }
            });
        }
        else
        {
            checkout.OnMoveGo(_ =>
            {
                if (++goCount == 2 && !nestedRan)
                {
                    nestedRan = true;
                    checkout.ScanWithBaggingHandoff(1, handoff);
                }

                return true;
            });
        }

        checkout.ScanWithBaggingHandoff(0, handoff);
        checkout.OnMoveGo(null);
        checkout.OnAfterMoveGo(null);
        Assert.True(nestedRan);
        checkout.Settle();
        checkout.AssertSupportedRest(3);

        Assert.True(checkout.IsSelectable(2), $"Line 2 not selectable: {checkout.DumpPoses()}");
        Vector3 line2Before = checkout.RestPosition(2);
        checkout.ScanWithBaggingHandoff(2, handoff);
        checkout.Settle();
        Assert.Equal(3, checkout.ScannedCount);
        checkout.AssertSupportedRest(3);
        Assert.True(
            Vector3.Distance(checkout.RestPosition(2), line2Before) > 0.01f,
            $"Line 2 stayed stranded at counter: {checkout.DumpPoses()}"
        );
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void ReentrantNestedScanOnMmmDoesNotModifySettleCandidatesDuringEnumeration(
        int triggerGo,
        bool afterGo
    )
    {
        using var handoff = new ShippingScanHandoff();
        using var checkout = CreateMeasuredCheckout("MMM", RegisterLayout.CounterView);
        checkout.Begin();
        checkout.Settle();

        int goCount = 0;
        bool nestedRan = false;
        if (afterGo)
        {
            checkout.OnAfterMoveGo(_ =>
            {
                if (++goCount == triggerGo && !nestedRan)
                {
                    nestedRan = true;
                    checkout.ScanWithBaggingHandoff(1, handoff);
                }
            });
        }
        else
        {
            checkout.OnMoveGo(_ =>
            {
                if (++goCount == triggerGo && !nestedRan)
                {
                    nestedRan = true;
                    checkout.ScanWithBaggingHandoff(1, handoff);
                }

                return true;
            });
        }

        checkout.ScanWithBaggingHandoff(0, handoff);
        checkout.OnMoveGo(null);
        checkout.OnAfterMoveGo(null);
        Assert.True(nestedRan);
        checkout.Settle();
        checkout.AssertSupportedRest(3);

        Assert.True(checkout.IsSelectable(2), $"Line 2 not selectable: {checkout.DumpPoses()}");
        checkout.ScanWithBaggingHandoff(2, handoff);
        checkout.Settle();
        Assert.Equal(3, checkout.ScannedCount);
        checkout.AssertSupportedRest(3);
    }

    private static Checkout CreateMeasuredCheckout(string basket, RegisterLayout layout)
    {
        CounterItemSpec[] measured = WidenedShippingCounter.MixedBasket();
        int[] indices = basket.Select(format => BasketFormats.IndexOf(format)).ToArray();
        return new Checkout(
            indices.Select(index => MixedFormats[index]).ToArray(),
            indices.Select(index => measured[index]).ToArray(),
            layout
        );
    }

    private static void AdvanceInvariantFrames(
        Checkout checkout,
        ref int frame,
        int frames,
        string scenario
    )
    {
        for (int i = 0; i < frames; i++)
        {
            checkout.AdvanceFrame();
            checkout.AssertMotionFrame(++frame, scenario);
        }
    }

    [Fact]
    public void ClearingDuringACommittedDisplacementSettlesEveryItem()
    {
        using var checkout = CreateAstraReserveBasket();
        SettleAstraReserveBasket(checkout);
        using var handoff = new ShippingScanHandoff();
        checkout.ScanWithBaggingHandoff(1, handoff);
        for (int frame = 0; frame < 24; frame++)
        {
            checkout.AdvanceFrame();
        }

        Assert.True(checkout.ItemBox(3).MinUp > 0.05f);

        checkout.Clear();

        Assert.False(checkout.OwnsLayout);
        checkout.AssertAstraBasketFlush();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmMixedBasketScansStayWithinThreeMilliseconds(bool customerView)
    {
        RegisterLayout layout = customerView
            ? RegisterLayout.CustomerView
            : RegisterLayout.CounterView;
        const int warmup = 3;
        var mangaScans = new double[7];
        var doujinScans = new double[7];
        for (int sample = 0; sample < warmup + mangaScans.Length; sample++)
        {
            using var checkout = new Checkout(
                MixedFormats,
                WidenedShippingCounter.MixedBasket(),
                layout
            );
            checkout.Begin();
            checkout.Settle();
            long start = Stopwatch.GetTimestamp();
            checkout.Scan(3);
            double mangaMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            checkout.Settle();
            start = Stopwatch.GetTimestamp();
            checkout.Scan(5);
            double doujinMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.True(checkout.UsesUnderpass(5));
            checkout.Settle();

            if (sample >= warmup)
            {
                mangaScans[sample - warmup] = mangaMs;
                doujinScans[sample - warmup] = doujinMs;
            }
        }

        // The median tolerates isolated scheduler and GC pauses in the test host.
        Array.Sort(mangaScans);
        Array.Sort(doujinScans);
        double mangaMedian = mangaScans[mangaScans.Length / 2];
        double doujinMedian = doujinScans[doujinScans.Length / 2];
        string timing = FormattableString.Invariant(
            $"{layout.id} median scan (Manga {mangaMedian:F2} ms, Doujin {doujinMedian:F2} ms)"
        );
        output.WriteLine(timing);
        Assert.True(
            mangaMedian <= 3.0 && doujinMedian <= 3.0,
            $"{timing} exceeded the 3 ms budget."
        );
    }

    [Theory]
    [InlineData(1f / 60f)]
    [InlineData(1f / 30f)]
    public void RapidInterleavedGoodsAndDoujinStaySeparated(float frameSeconds)
    {
        using var checkout = new Checkout(
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Doujin],
            [
                new(0, CounterItemKind.FlatStackable, 0.07800005f, 0.178000078f, 0.0148000773f),
                new(1, CounterItemKind.FlatBase, 0.184588566f, 0.259098023f, 0.0121794418f),
                new(2, CounterItemKind.FlatStackable, 0.07800003f, 0.178000078f, 0.0148000717f),
                new(3, CounterItemKind.FlatBase, 0.184366658f, 0.258956462f, 0.009787425f),
            ]
        );
        checkout.Begin();
        checkout.Settle();
        for (int line = 0; line < 4; line++)
        {
            checkout.Scan(line);
            float wait = line == 3 ? 2f : 0.10f;
            for (float elapsed = 0f; elapsed < wait; elapsed += frameSeconds)
            {
                checkout.AdvanceFrame(
                    frameSeconds,
                    () => checkout.AssertVisibleClearance(expected: 4)
                );
                checkout.AssertVisibleClearance(expected: 4);
            }
        }

        checkout.AssertSettled(expected: 4);
    }

    [Fact]
    public void MixedBasketStaysClearThroughEveryInitialRevealFrame()
    {
        using var checkout = new Checkout(MixedFormats, WidenedShippingCounter.MixedBasket());
        var plan = CounterLayoutPlanner.PlanUnscanned(
            WidenedShippingCounter.MixedBasket(),
            checkout.Surface
        );
        Assert.Equal(8, plan.Count);
        foreach (CounterPlacement placement in plan)
        {
            CounterBox3D box = CounterFlightPlanner.RestingBox(placement);
            var column = new CounterBox3D(
                box.MinX,
                box.MaxX,
                box.MinY,
                box.MaxY,
                box.MinUp,
                box.MaxUp + 0.16f
            );
            checkout.AssertClear(column);
        }

        checkout.Begin();
        for (int frame = 0; frame < 90; frame++)
        {
            checkout.AssertVisibleClearance(expected: 8);
            checkout.AdvanceFrame();
            Assert.True(
                checkout.OwnsLayout,
                $"Lost the checkout layout on reveal frame {frame + 1}."
            );
        }

        checkout.AssertSettled(expected: 8);
    }

    [Fact]
    public void MixedBasketCompletesSequentialScansWithALowDoujinUnderpass()
    {
        using var checkout = new Checkout(MixedFormats, WidenedShippingCounter.MixedBasket());
        checkout.Begin();
        checkout.Settle();
        checkout.Scan(3);
        checkout.Settle();
        float mangaHeight = checkout.RestPosition(3).y;
        checkout.Scan(5);
        Assert.True(checkout.UsesUnderpass(5));
        for (int frame = 0; frame < 60; frame++)
        {
            checkout.AssertVisibleClearance(expected: 8);
            Assert.InRange(checkout.ItemBox(5).MinUp, -0.0005f, 0.05f);
            checkout.AdvanceFrame();
        }

        Assert.True(checkout.RestPosition(3).y > mangaHeight + 0.001f);
        Assert.InRange(checkout.ItemBox(5).MinUp, -0.0005f, 0.002f);
        checkout.ScanAndSettle([4, 7]);
        checkout.AssertSettled(expected: 8);
        checkout.ScanAndSettle([0, 1, 2, 6]);
        Assert.Equal(8, checkout.ScannedCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedBasketStagesInReserveAndStowsScannedOverflow(bool scanVisibleOnly)
    {
        using var checkout = new Checkout(
            [
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.DakimakuraPack,
                ProductFormat.DakimakuraPack,
            ]
        );
        checkout.Begin();
        checkout.Settle();
        Assert.InRange(checkout.VisibleCount, 1, 7);
        var first = checkout.ScanOverflowBasket(scanVisibleOnly);
        Assert.Equal(8, checkout.ScannedCount);
        Assert.InRange(checkout.VisibleCount, 1, 7);
        Assert.Equal(first.Position, checkout.RestPosition(first.Line));
        Assert.True(checkout.IsActive(first.Line));
        checkout.AssertSettled(checkout.VisibleCount);
    }

    [Fact]
    public void WidenedSurfaceStagesAllFourAstraBoxes()
    {
        using var checkout = new Checkout(
            [
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.DakimakuraPack,
                ProductFormat.DakimakuraPack,
            ]
        );
        checkout.Begin();
        checkout.Settle();
        checkout.AssertSettled(expected: 4);
    }

    [Theory]
    [InlineData(ProductFormat.Manga, ProductFormat.Goods, ProductFormat.Doujin)]
    [InlineData(ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.TcgBox)]
    [InlineData(
        ProductFormat.Goods,
        ProductFormat.Doujin,
        ProductFormat.Goods,
        ProductFormat.Doujin
    )]
    [InlineData(
        ProductFormat.Goods,
        ProductFormat.Doujin,
        ProductFormat.Goods,
        ProductFormat.Magazine
    )]
    [InlineData(
        ProductFormat.Tapestry,
        ProductFormat.Doujin,
        ProductFormat.Goods,
        ProductFormat.Doujin
    )]
    [InlineData(
        ProductFormat.Goods,
        ProductFormat.Doujin,
        ProductFormat.Goods,
        ProductFormat.Manga
    )]
    [InlineData(ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Tapestry)]
    [InlineData(ProductFormat.Goods, ProductFormat.Magazine, ProductFormat.Tapestry)]
    [InlineData(ProductFormat.TcgBox, ProductFormat.Doujin)]
    [InlineData(ProductFormat.TcgBox, ProductFormat.Magazine)]
    public void ShippingScanOrdersKeepEveryItemVisible(params ProductFormat[] formats)
    {
        using var checkout = new Checkout(formats);
        checkout.Begin();
        checkout.Settle();
        checkout.ScanAndSettle(Enumerable.Range(0, formats.Length));
        Assert.Equal(formats.Length, checkout.ScannedCount);
        checkout.AssertSettled(formats.Length);
    }

    [Theory]
    [InlineData(ProductFormat.Manga, ProductFormat.Manga)]
    [InlineData(ProductFormat.Figure, ProductFormat.Doujin, ProductFormat.Doujin)]
    [InlineData(ProductFormat.DakimakuraPack, ProductFormat.Figure, ProductFormat.Goods)]
    [InlineData(
        ProductFormat.Goods,
        ProductFormat.Doujin,
        ProductFormat.Goods,
        ProductFormat.Doujin
    )]
    [InlineData(
        ProductFormat.Goods,
        ProductFormat.Goods,
        ProductFormat.Doujin,
        ProductFormat.Doujin
    )]
    [InlineData(
        ProductFormat.Figure,
        ProductFormat.DakimakuraPack,
        ProductFormat.Goods,
        ProductFormat.Manga,
        ProductFormat.Manga,
        ProductFormat.Doujin,
        ProductFormat.Doujin,
        ProductFormat.Tapestry
    )]
    public void WidenedAstraBasketsStayClearWithRapidScans(params ProductFormat[] formats)
    {
        using var checkout = new Checkout(formats);
        checkout.Begin();
        checkout.Settle();
        checkout.ScanRapidly();
        Assert.Equal(formats.Length, checkout.ScannedCount);
        checkout.AssertSettled(formats.Length <= 4 ? formats.Length : checkout.VisibleCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void V011WidenedProfileMixedBasketWithTapestryRollStaysClearWithSneezeGuardToggle(
        bool includeSneezeGuard
    )
    {
        CounterSurface surface = WidenedShippingCounter.V011Surface(includeSneezeGuard);
        using var checkout = new Checkout(
            MixedFormats,
            WidenedShippingCounter.MixedBasket(),
            RegisterLayout.CounterView,
            surfaceOverride: surface
        );

        checkout.Begin();
        for (int frame = 0; frame < 90; frame++)
        {
            checkout.AssertVisibleClearance(expected: 8);
            checkout.AdvanceFrame();
        }

        checkout.AssertSettled(expected: 8);
        checkout.ScanAndSettle([0, 1, 2, 3, 4, 5, 6, 7]);
        Assert.Equal(8, checkout.ScannedCount);
        checkout.AssertSupportedRest(8);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void V011WidenedProfileRotatedGameAndCompanionsStayClearWithSneezeGuardToggle(
        bool includeSneezeGuard
    )
    {
        CounterSurface surface = WidenedShippingCounter.V011Surface(includeSneezeGuard);
        CounterItemSpec[] measured = WidenedShippingCounter.MixedBasket();
        // Rotated Game footprint (63 x 212 mm, upright height 302 mm) from §5.5 alongside Figure & Doujin.
        var rotatedGame = new CounterItemSpec(
            0,
            CounterItemKind.UprightBox,
            0.06293434f,
            0.211964518f,
            0.301964551f
        );
        using var checkout = new Checkout(
            [
                ProductFormat.Game,
                ProductFormat.Figure,
                ProductFormat.Doujin,
                ProductFormat.Tapestry,
            ],
            [rotatedGame, measured[0], measured[5], measured[7]],
            RegisterLayout.CounterView,
            surfaceOverride: surface
        );

        checkout.Begin();
        checkout.Settle();
        checkout.AssertSettled(expected: 4);
        checkout.ScanAndSettle([0, 1, 2, 3]);
        Assert.Equal(4, checkout.ScannedCount);
        checkout.AssertSupportedRest(4);
    }

    [Fact]
    public void V011WidenedProfileKeepsScannedAndUnscannedGoodsClearOfProtrudingRackStock()
    {
        // Protruding merchandise hanging from the shifted right-side rack (+0.160 m from vanilla).
        CounterPropObstacle[] rackStock =
        [
            new(
                "RackStock/FX_RegisterCounter_slot_Peg124_0545",
                0.610f,
                0.960f,
                -0.230f,
                0.010f,
                0.050f,
                0.420f
            ),
        ];
        CounterSurface surface = WidenedShippingCounter.V011Surface(
            includeSneezeGuard: true,
            extraObstacles: rackStock
        );
        using var checkout = new Checkout(
            MixedFormats,
            WidenedShippingCounter.MixedBasket(),
            RegisterLayout.CounterView,
            surfaceOverride: surface
        );

        checkout.Begin();
        checkout.Settle();
        checkout.AssertSettled(expected: 8);
        checkout.ScanRapidly();
        Assert.Equal(8, checkout.ScannedCount);
        checkout.AssertSupportedRest(checkout.VisibleCount);
    }

    private sealed class Checkout : IDisposable
    {
        private readonly CounterRuntimeHarness _harness;
        private readonly GameObject[] _objects;
        private readonly CounterItem[] _items;
        private readonly Vector3[] _sizes;
        private readonly CheckoutLine[] _lines;
        private readonly Register _register;

        internal Checkout(
            ProductFormat[] formats,
            CounterItemSpec[]? measured = null,
            RegisterLayout? layout = null,
            CounterSurface? surfaceOverride = null
        )
        {
            layout ??= RegisterLayout.CounterView;
            Surface =
                surfaceOverride
                ?? WidenedShippingCounter.Surface(
                    (layout.goods.x, layout.goods.y),
                    (layout.bagging.x, layout.bagging.y)
                );
            _harness = new CounterRuntimeHarness
            {
                RegisterSurface = Surface,
                TrackMoveGenerations = true,
                ValidateLaunches = true,
                NormalizeWrittenRotations = true,
            };
            _objects = new GameObject[formats.Length];
            _items = new CounterItem[formats.Length];
            _sizes = new Vector3[formats.Length];
            _lines = new CheckoutLine[formats.Length];
            for (int line = 0; line < formats.Length; line++)
            {
                ProductFormat format = formats[line];
                Vector3 size = measured is null ? CheckoutSize(format) : LocalSize(measured[line]);
                _sizes[line] = size;
                (_objects[line], _items[line]) = CreateCheckoutProduct(
                    _harness,
                    line,
                    format,
                    size
                );
                _lines[line] = new CheckoutLine();
            }

            // Shipping Register.Begin appends items in product ID order, independently of the line list.
            CounterItem[] registerOrder = _items
                .OrderBy(item => IdOrder(item.product.Format))
                .ToArray();
            foreach (CounterItem item in registerOrder)
            {
                item.restRot = new Quaternion(0.70710677f, 0f, 0f, 0.70710677f);
                item.restPos = new Vector3(0.365f, 0.003f, 0.060f);
                _harness.SetPose(
                    _objects[item.line],
                    item.restPos + new Vector3(0f, 0.22f, -0.12f),
                    item.restRot
                );
            }

            _register = CreateRegisterWithSession(CheckoutStep.Scanning, _lines, registerOrder);
        }

        internal CounterSurface Surface { get; }
        internal bool OwnsLayout => CounterRuntimeHarness.HasRegisterState(_register);
        internal int LastScanEvaluations => CounterRuntimeHarness.LastScanEvaluations(_register);
        internal int VisibleCount => _items.Count(IsVisible);
        internal int ScannedCount => _lines.Count(static line => line.scanned);

        internal bool IsActive(int line) => _harness.IsActive(_objects[line]);

        internal Vector3 RestPosition(int line) => _items[line].restPos;

        internal CounterBox3D ItemBox(int line) => Box(_items[line]);

        internal bool UsesUnderpass(int line) =>
            _harness.GetComponent<CounterUnderpassMove>(_objects[line]) is { } underpass
            && _harness.IsEnabled(underpass);

        internal void Begin()
        {
            CounterRuntimeHarness.InvokeBegin(_register);
            Assert.True(
                OwnsLayout,
                $"Layout was released after {_harness.MoveGoCalls.Count} initial moves."
            );
        }

        internal void AdvanceFrame(
            float deltaTime = 1f / 60f,
            Action? afterFirstUnderpass = null
        ) => _harness.StepFrame(deltaTime, afterFirstUnderpass);

        internal void OnMoveGo(Predicate<CounterRuntimeHarness.MoveGoCall>? callback) =>
            _harness.AllowMove = callback;

        internal void OnAfterMoveGo(Action<CounterRuntimeHarness.MoveGoCall>? callback) =>
            _harness.AfterMoveGo = callback;

        internal void Scan(int line) =>
            SimulateShippingScan(_register, _lines, _objects[line], _items[line]);

        internal string DumpPoses() =>
            string.Join(
                "\n",
                _items.Select(item =>
                    $"line {item.line} {(_lines[item.line].scanned ? "S" : "U")} {Box(item)} rest {item.restPos.x:F4},{item.restPos.z:F4},{item.restPos.y:F4} active {IsActive(item.line)}"
                )
            );

        internal bool IsSelectable(int line) =>
            !_lines[line].scanned && IsVisible(_items[line]) && ItemBox(line).MinUp >= -0.001f;

        internal void ScanWithBaggingHandoff(int line, ShippingScanHandoff handoff)
        {
            handoff.Scan(_register, _items[line]);
            Assert.True(_lines[line].scanned);
        }

        internal void ScanWithBaggingHandoff(int line)
        {
            CounterItem item = _items[line];
            _lines[line].scanned = true;
            CounterRuntimeHarness.InvokeStopAtScan(_objects[line], _register, item);
            var preservesTrack = CounterRuntimeHarness.GetCompiled<
                Func<Register, CounterItem, bool>
            >(
                typeof(RegisterGoods),
                nameof(RegisterGoods.HasLayoutMotion),
                [typeof(Register), typeof(CounterItem)]
            );
            if (!preservesTrack(_register, item))
            {
                CounterRuntimeHarness.StubCounterMoveGo(
                    _objects[line],
                    new Vector3(Surface.BaggingAnchor.X, 0.003f, Surface.BaggingAnchor.Y),
                    item.restRot,
                    0.32f,
                    0f,
                    0.12f
                );
            }

            CounterRuntimeHarness.InvokeScan(_register, item);
        }

        internal void Clear() => CounterRuntimeHarness.InvokeClear(_register);

        internal void ScanAndSettle(IEnumerable<int> order)
        {
            foreach (int line in order)
            {
                Scan(line);
                Settle();
                AssertSettled(VisibleCount);
            }
        }

        internal (int Line, Vector3 Position) ScanOverflowBasket(bool scanVisibleOnly)
        {
            (int Line, Vector3 Position)? first = null;
            for (int i = 0; i < _items.Length; i++)
            {
                int line = scanVisibleOnly
                    ? _items.First(item => !_lines[item.line].scanned && IsVisible(item)).line
                    : _register.items[i].line;
                Scan(line);
                Settle();
                if (first is null && IsActive(line))
                {
                    first = (line, RestPosition(line));
                }

                AssertSettled(VisibleCount);
            }

            return first ?? throw new InvalidOperationException("No scanned items stayed visible.");
        }

        internal void ScanRapidly()
        {
            for (int i = 0; i < _items.Length; i++)
            {
                int line = _items
                    .Where(item => !_lines[item.line].scanned && IsVisible(item))
                    .OrderByDescending(static item => item.restPos.y)
                    .First()
                    .line;
                Scan(line);
                for (int frame = 0; frame < 8; frame++)
                {
                    AdvanceFrame();
                    AssertVisibleClearance(VisibleCount);
                }
            }

            Settle();
        }

        internal void Settle()
        {
            AdvanceFrames(_harness, 120);
            Assert.True(OwnsLayout);
        }

        internal void AssertSettled(int expected)
        {
            AssertVisibleClearance(expected);
            foreach (CounterItem item in _items.Where(IsVisible))
            {
                Assert.InRange(
                    Vector3.Distance(_harness.PoseOf(_objects[item.line]).Position, item.restPos),
                    0f,
                    0.0001f
                );
            }
        }

        private static bool HasStackContact(CounterBox3D a, CounterBox3D b, float tolerance) =>
            Mathf.Abs(a.MinUp - b.MaxUp) <= tolerance || Mathf.Abs(b.MinUp - a.MaxUp) <= tolerance;

        internal void AssertMotionFrame(int frame, string scenario, bool allowStackContact = true)
        {
            Assert.True(OwnsLayout, $"{scenario}: lost checkout layout at frame {frame}.");
            Span<CounterBox3D> boxes = stackalloc CounterBox3D[_items.Length];
            foreach (CounterItem item in _items)
            {
                int line = item.line;
                if (!IsVisible(item))
                {
                    boxes[line] = default;
                    continue;
                }

                var box = Box(item);
                boxes[line] = box;
                foreach (CounterPropObstacle prop in Surface.Obstacles)
                {
                    if (box.Intersects(prop.AsBox3D(), 0f))
                    {
                        Assert.Fail(
                            $"{scenario}: line {line} overlaps {prop.Name} on frame {frame}."
                        );
                    }
                }

                for (int other = 0; other < line; other++)
                {
                    if (
                        box.Intersects(boxes[other], 0f)
                        && !(allowStackContact && HasStackContact(box, boxes[other], 0.0005f))
                    )
                    {
                        Assert.Fail(
                            $"{scenario}: lines {other} and {line} overlap on frame {frame}: {boxes[other]} and {box}."
                        );
                    }
                }
            }

            if (!_items.Any(IsMoving))
            {
                AssertSupportedBoxes(boxes, $"{scenario} at frame {frame}");
            }
        }

        private bool IsMoving(CounterItem item) =>
            IsActive(item.line)
            && (
                IsMotionEnabled<CounterMove>(item.line)
                || IsMotionEnabled<CounterUnderpassMove>(item.line)
                || IsMotionEnabled<CounterMovePath>(item.line)
            );

        private bool IsMotionEnabled<T>(int line)
            where T : Behaviour =>
            _harness.GetComponent<T>(_objects[line]) is { } motion && _harness.IsEnabled(motion);

        internal void AssertSupportedRest(int expected)
        {
            AssertSettled(expected);
            Assert.DoesNotContain(_items, IsMoving);
            AssertSupportedBoxes(
                _items.Select(item => IsVisible(item) ? Box(item) : default).ToArray(),
                "At rest"
            );
        }

        private void AssertSupportedBoxes(ReadOnlySpan<CounterBox3D> boxes, string scenario)
        {
            for (int line = 0; line < boxes.Length; line++)
            {
                CounterBox3D box = boxes[line];
                if (Mathf.Abs(box.MinUp) > 0.001f && !HasSupport(box, boxes))
                {
                    Assert.Fail(
                        $"{scenario}: line {line} has no support at {box.MinUp:F6} m. {DumpPoses()}"
                    );
                }
            }
        }

        private static bool HasSupport(CounterBox3D box, ReadOnlySpan<CounterBox3D> boxes)
        {
            foreach (CounterBox3D below in boxes)
            {
                // Allow 1 mm of stack spacing and 1 micron for pose projection rounding.
                if (
                    Mathf.Abs(box.MinUp - below.MaxUp) <= 0.001001f
                    && box.MinX < below.MaxX
                    && below.MinX < box.MaxX
                    && box.MinY < below.MaxY
                    && below.MinY < box.MaxY
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal void AssertAstraBasketFlush()
        {
            AssertSettled(expected: 5);
            foreach (CounterItem item in _items.Where(IsVisible))
            {
                Assert.InRange(Box(item).MinUp, -0.000001f, 0.000001f);
            }
        }

        internal void AssertVisibleClearance(int expected)
        {
            CounterBox3D[] boxes = _items.Where(IsVisible).Select(Box).ToArray();
            Assert.Equal(expected, boxes.Length);
            for (int i = 0; i < boxes.Length; i++)
            {
                AssertClear(boxes[i]);
                for (int j = 0; j < i; j++)
                {
                    Assert.False(
                        boxes[i].Intersects(boxes[j], 0.0005f),
                        $"Item overlaps at {boxes[i]} and {boxes[j]}."
                    );
                }
            }
        }

        internal void AssertClear(CounterBox3D box)
        {
            Assert.InRange(
                box.MinX,
                Surface.SupportBounds.MinX - 0.0005f,
                Surface.SupportBounds.MaxX
            );
            Assert.InRange(
                box.MaxX,
                Surface.SupportBounds.MinX,
                Surface.SupportBounds.MaxX + 0.0005f
            );
            Assert.InRange(
                box.MinY,
                Surface.SupportBounds.MinY - 0.0005f,
                Surface.SupportBounds.MaxY
            );
            Assert.InRange(
                box.MaxY,
                Surface.SupportBounds.MinY,
                Surface.SupportBounds.MaxY + 0.0005f
            );
            Assert.All(
                Surface.Obstacles,
                prop =>
                    Assert.False(
                        box.Intersects(prop.AsBox3D(), 0.0005f),
                        $"{box} overlaps {prop.Name}."
                    )
            );
        }

        private bool IsVisible(CounterItem item) =>
            _harness.IsActive(_objects[item.line])
            && _harness.PoseOf(_objects[item.line]).Position.y >= -1f;

        private CounterBox3D Box(CounterItem item)
        {
            var (position, rotation) = _harness.PoseOf(_objects[item.line]);
            Vector3 size = _sizes[item.line];
            var orientation = new Numerics.Quaternion(
                rotation.x,
                rotation.y,
                rotation.z,
                rotation.w
            );
            var center =
                new Numerics.Vector3(position.x, position.y, position.z)
                + Numerics.Vector3.Transform(new(0f, size.y / 2f, -size.z / 2f), orientation);
            var halfExtent =
                Numerics.Vector3.Abs(
                    Numerics.Vector3.Transform(new(size.x / 2f, 0f, 0f), orientation)
                )
                + Numerics.Vector3.Abs(
                    Numerics.Vector3.Transform(new(0f, size.y / 2f, 0f), orientation)
                )
                + Numerics.Vector3.Abs(
                    Numerics.Vector3.Transform(new(0f, 0f, size.z / 2f), orientation)
                );
            return new CounterBox3D(
                center.X - halfExtent.X,
                center.X + halfExtent.X,
                center.Z - halfExtent.Z,
                center.Z + halfExtent.Z,
                center.Y - halfExtent.Y,
                center.Y + halfExtent.Y
            );
        }

        private static Vector3 LocalSize(CounterItemSpec spec) =>
            spec.Kind == CounterItemKind.UprightBox
                ? new(spec.Width, spec.Height, spec.Depth)
                : new(spec.Width, spec.Depth, spec.Height);

        private static int IdOrder(ProductFormat format) =>
            format switch
            {
                ProductFormat.DakimakuraPack => 0,
                ProductFormat.Doujin => 1,
                ProductFormat.Figure => 2,
                ProductFormat.Game => 3,
                ProductFormat.Manga => 4,
                _ => 5,
            };

        public void Dispose() => _harness.Dispose();
    }
}
