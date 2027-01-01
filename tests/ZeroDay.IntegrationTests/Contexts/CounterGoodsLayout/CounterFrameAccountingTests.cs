using System;
using System.Linq;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.CounterIntegrationFixtures;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class CounterFrameAccountingTests
{
    [Theory]
    [InlineData(0, 1, 0.35f)]
    [InlineData(1, 0, 0.35f)]
    [InlineData(0, 1, 0.60f)]
    [InlineData(1, 0, 0.60f)]
    public void RuntimeScanPipelinePreservesDisplayedPoseAndClearsScannedFigureAtSixtyHz(
        int figureLine,
        int boxLine,
        float secondScanTime
    )
    {
        using var harness = new CounterRuntimeHarness
        {
            RegisterStandFootprint = new CounterZoneBounds(0.6208f, 0.8185f, 0.1580f, 0.3008f),
        };
        (GameObject figureGo, CounterItem figureItem) = CreateCheckoutProduct(
            harness,
            figureLine,
            ProductFormat.Figure
        );
        (GameObject boxGo, CounterItem boxItem) = CreateCheckoutProduct(
            harness,
            boxLine,
            ProductFormat.TcgBox
        );
        CheckoutLine[] lines = [new CheckoutLine(), new CheckoutLine()];
        Register register = CreateRegisterWithSession(
            CheckoutStep.Scanning,
            lines,
            [figureItem, boxItem]
        );

        CounterRuntimeHarness.InvokeBegin(register);
        AdvanceFrames(harness, 60);

        (float snapJump, int collidingFrames) = RunTwoScansAtSixtyHz(
            harness,
            register,
            lines,
            figureGo,
            figureItem,
            boxGo,
            boxItem,
            secondScanTime
        );

        Assert.True(
            snapJump < 0.001f,
            $"Expected zero snap jump across scan two at {secondScanTime:F2}s, observed {snapJump * 1000f:F1} mm."
        );
        Assert.Equal(0, collidingFrames);
        Assert.False(harness.IsEnabled(harness.GetComponent<CounterMove>(figureGo)!));
        Assert.False(harness.IsEnabled(harness.GetComponent<CounterMove>(boxGo)!));
    }

    [Fact]
    public void VerticalRevealKeepsUprightBoxesInsideTabletopInsetAndClearOfPropsAtSixtyHz()
    {
        CounterSurface surface = MainTillSurface();
        using var harness = new CounterRuntimeHarness { RegisterSurface = surface };
        (GameObject figureGo, CounterItem figureItem) = CreateCheckoutProduct(
            harness,
            0,
            ProductFormat.Figure
        );
        (GameObject pillowGo, CounterItem pillowItem) = CreateCheckoutProduct(
            harness,
            1,
            ProductFormat.DakimakuraPack
        );
        Register register = CreateRegisterWithSession(
            CheckoutStep.Scanning,
            [new CheckoutLine(), new CheckoutLine()],
            [figureItem, pillowItem]
        );

        RevealAudit audit = RunVerticalRevealAudit(
            harness,
            register,
            surface,
            (figureGo, ProductFormat.Figure),
            (pillowGo, ProductFormat.DakimakuraPack)
        );

        Assert.Equal(0, audit.OutOfSupportFrames);
        Assert.Equal(0, audit.PropOverlapFrames);
        Assert.True(
            audit.MaxHorizontalDriftMeters < 0.001f,
            $"Expected strictly vertical reveal, observed {audit.MaxHorizontalDriftMeters * 1000f:F2} mm horizontal drift."
        );
        Assert.True(
            audit.MaxTiltDeviationDeg < 0.5f,
            $"Expected zero roll tilt during reveal, observed {audit.MaxTiltDeviationDeg:F2} deg."
        );
    }

    [Theory]
    [InlineData(0.000f)]
    [InlineData(0.020f)]
    public void RuntimeUnderpassSlidesDoujinUnderBaggedMangaAtLowHeightWithoutPropOverlap(
        float elevatedStartUp
    )
    {
        CounterSurface surface = MainTillSurface();
        using var harness = new CounterRuntimeHarness { RegisterSurface = surface };
        (GameObject mangaGo, CounterItem mangaItem) = CreateCheckoutProduct(
            harness,
            0,
            ProductFormat.Manga
        );
        (GameObject doujinGo, CounterItem doujinItem) = CreateCheckoutProduct(
            harness,
            1,
            ProductFormat.Doujin
        );
        CheckoutLine[] lines = [new CheckoutLine(), new CheckoutLine()];
        Register register = CreateRegisterWithSession(
            CheckoutStep.Scanning,
            lines,
            [mangaItem, doujinItem]
        );

        RuntimeUnderpassAudit audit = RunRuntimeUnderpassAudit(
            harness,
            register,
            lines,
            surface,
            mangaGo,
            mangaItem,
            doujinGo,
            doujinItem,
            elevatedStartUp
        );

        Assert.True(audit.UsedUnderpassMove);
        Assert.True(
            audit.PeakDoujinBaseUp <= 0.025f,
            $"Expected low underpass <= 0.025m, observed {audit.PeakDoujinBaseUp:F4}m."
        );
        Assert.True(
            audit.MinCeilingClearanceMeters >= 0.002f - 0.0002f,
            $"Expected >= 2mm ceiling clearance, observed {audit.MinCeilingClearanceMeters * 1000f:F2} mm."
        );
        Assert.Equal(BaggingZonePacker.StackGapMeters, audit.FinalStackGapMeters, precision: 3);
        Assert.Equal(0, audit.PropOverlapFrames);
        Assert.Equal(0, audit.OutOfSupportFrames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnscannedReflowNeverSweepsBookThroughScannerOrActiveScanFlightOnBothTills(
        bool useMainTill
    )
    {
        CounterSurface surface = useMainTill ? FullMainTillSurface() : SmallTillSurface();
        ProductFormat[] basket = useMainTill
            ?
            [
                ProductFormat.Goods,
                ProductFormat.Doujin,
                ProductFormat.Goods,
                ProductFormat.Magazine,
            ]
            : [ProductFormat.Manga, ProductFormat.Doujin, ProductFormat.Doujin];
        int[] scanOrder = useMainTill ? [0, 1, 2, 3] : [0, 1, 2];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            scanOrder,
            rapidCadenceSeconds: null
        );

        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(ProductFormat.Doujin)]
    [InlineData(ProductFormat.Magazine)]
    public void MultiBaseUnderpassSequenceNeverPlaysInvalidSlideThroughBaggedSheet(
        ProductFormat lastBase
    )
    {
        CounterSurface surface = FullMainTillSurface();
        ProductFormat[] basket =
        [
            ProductFormat.Goods,
            ProductFormat.Doujin,
            ProductFormat.Goods,
            lastBase,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            [0, 1, 2, 3],
            rapidCadenceSeconds: null
        );

        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UprightDakimakuraPackAndFigureScansNeverClipRackOrSneezeGuard(bool rapidCadence)
    {
        CounterSurface surface = FullMainTillSurface();
        ProductFormat[] basket =
        [
            ProductFormat.DakimakuraPack,
            ProductFormat.Figure,
            ProductFormat.Goods,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            [0, 1, 2],
            rapidCadence ? 0.10f : null
        );

        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public void RapidOneHundredMsBookScansHaveZeroMidAirOverlapAndImmediateAccounting(
        bool useMainTill,
        int bookCount
    )
    {
        CounterSurface surface = useMainTill ? FullMainTillSurface() : SmallTillSurface();
        ProductFormat[] basket = Enumerable.Repeat(ProductFormat.Manga, bookCount).ToArray();

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            scanOrder: null,
            rapidCadenceSeconds: 0.10f
        );

        Assert.Equal(bookCount, audit.ScannedLineCount);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Fact]
    public void ReserveItemScannedBelowTableRevealsVerticallyAboveTableWithoutPassThrough()
    {
        CounterSurface surface = FullMainTillSurface();
        ProductFormat[] basket = [ProductFormat.Figure, ProductFormat.Doujin, ProductFormat.Doujin];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            [2, 0, 1],
            rapidCadenceSeconds: 0.10f,
            forceReserveLine: 1
        );

        Assert.Equal(3, audit.ScannedLineCount);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Fact]
    public void EightItemMixedBasketRapidScanHasZeroCrossingsOrPropOverlaps()
    {
        CounterSurface surface = FullMainTillSurface();
        ProductFormat[] basket =
        [
            ProductFormat.Figure,
            ProductFormat.DakimakuraPack,
            ProductFormat.Goods,
            ProductFormat.Manga,
            ProductFormat.Manga,
            ProductFormat.Doujin,
            ProductFormat.Doujin,
            ProductFormat.Tapestry,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            scanOrder: null,
            rapidCadenceSeconds: 0.10f
        );

        Assert.Equal(basket.Length, audit.ScannedLineCount);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R2_1TwoGoodsTwoDoujinsRemainAllFourVisibleAboveCounterUnderSlowAndRapidCadence(
        bool rapidCadence
    )
    {
        CounterSurface surface = RealTill1CounterViewSurface();
        ProductFormat[] basket =
        [
            ProductFormat.Goods,
            ProductFormat.Goods,
            ProductFormat.Doujin,
            ProductFormat.Doujin,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            [0, 1, 2, 3],
            rapidCadence ? 0.10f : null
        );

        Assert.Equal(4, audit.ScannedLineCount);
        Assert.Equal(4, audit.ActiveVisibleCount);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R2_1InterleavedGoodsDoujinRemainAllFourVisibleAboveCounterUnderSlowAndRapidCadence(
        bool rapidCadence
    )
    {
        CounterSurface surface = RealTill1CounterViewSurface();
        ProductFormat[] basket =
        [
            ProductFormat.Goods,
            ProductFormat.Doujin,
            ProductFormat.Goods,
            ProductFormat.Doujin,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            surface,
            basket,
            [0, 1, 2, 3],
            rapidCadence ? 0.10f : null
        );

        Assert.Equal(4, audit.ScannedLineCount);
        Assert.Equal(4, audit.ActiveVisibleCount);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R2_1RapidDelayedIncomingOriginDoesNotForceFourthSheetIntoOverflow(bool rapidCadence)
    {
        // Compact bay matching Till 1's clear opening between ScannerStand (0.252) and
        // RegisterBagStand/Printer (0.621) so line 2's delayed origin occupies the same
        // bay that line 3's underpass inserts into.
        var bay = new CounterSurface(
            new CounterZoneBounds(0.26f, 0.62f, -0.04f, 0.28f),
            [],
            CounterSurface.DefaultLateralClearanceMeters,
            CounterSurface.DefaultVerticalClearanceMeters,
            goodsAnchor: (0.365f, 0.06f),
            baggingAnchor: (0.53f, 0.085f),
            useSoftAnchors: true
        );
        ProductFormat[] basket =
        [
            ProductFormat.Goods,
            ProductFormat.Goods,
            ProductFormat.Doujin,
            ProductFormat.Doujin,
        ];

        MotionSequenceAudit audit = RunSaleSequenceAudit(
            bay,
            basket,
            [0, 1, 3, 2],
            rapidCadence ? 0.10f : null
        );

        Assert.Equal(4, audit.ScannedLineCount);
        Assert.Equal(4, audit.ActiveVisibleCount);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.BelowTableFrames);
        Assert.True(
            audit.MaxFinalPoseError < 0.002f,
            $"Final pose error {audit.MaxFinalPoseError:F6} m"
        );
    }

    [Fact]
    public void ConsecutiveMatchingFormatsKeepAllThreeIndividualSaleLines()
    {
        MotionSequenceAudit audit = RunSaleSequenceAudit(
            MainTillSurface(),
            [ProductFormat.Manga, ProductFormat.Manga, ProductFormat.Manga],
            scanOrder: [2, 1, 0],
            rapidCadenceSeconds: 1f / 60f
        );

        Assert.Equal(3, audit.ScannedLineCount);
        Assert.Equal(3, audit.ActiveVisibleCount);
        Assert.Equal(0, audit.ItemCrossings);
        Assert.Equal(0, audit.PropOverlaps);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct MotionSequenceAudit(
        int ScannedLineCount,
        int ActiveVisibleCount,
        int PropOverlaps,
        int ItemCrossings,
        int BelowTableFrames,
        float MaxFinalPoseError
    );

    private static CounterSurface FullMainTillSurface() =>
        new(
            new CounterZoneBounds(-0.7997f, 0.7997f, -0.3097f, 0.2897f),
            [
                .. MainTillSurface().Obstacles,
                new(
                    "FX_RegisterCounter_SneezeGuard",
                    -0.3000f,
                    0.2000f,
                    -0.0600f,
                    0.0600f,
                    -0.0035f,
                    0.6515f
                ),
                new(
                    "FX_RegisterCounter_Mouse_LOD0",
                    -0.3900f,
                    -0.2100f,
                    0.0800f,
                    0.2300f,
                    -0.0035f,
                    0.0346f
                ),
                new(
                    "FX_RegisterCounter_Monitor_LOD0",
                    -0.8250f,
                    -0.3350f,
                    -0.1925f,
                    -0.0275f,
                    -0.0034f,
                    0.3965f
                ),
                new(
                    "FX_RegisterCounter_Keyboard_LOD0",
                    -0.7642f,
                    -0.3958f,
                    0.0850f,
                    0.2325f,
                    -0.0034f,
                    0.0248f
                ),
                new("cab_mouse", -0.7487f, -0.2973f, -0.1092f, 0.0915f, -0.0093f, 0.0098f),
                new("cab_mon1", -0.7604f, -0.5719f, -0.2154f, -0.0736f, -0.0096f, 0.1012f),
                new("cab_mon0", -0.7496f, -0.5825f, -0.2084f, -0.0730f, -0.0099f, 0.1030f),
                new("cab_kb", -0.7609f, -0.5781f, -0.1094f, 0.0859f, -0.0094f, 0.0064f),
                new("cab_card", 0.0876f, 0.1064f, -0.1186f, 0.0223f, -0.0121f, 0.0094f),
                new("cab_pos0", -0.0022f, 0.0832f, 0.0282f, 0.0739f, -0.0122f, 0.0104f),
                new("cab_pos1", -0.0022f, 0.0832f, 0.0209f, 0.0579f, -0.0122f, 0.0104f),
                new("cab_scan_plug", 0.0006f, 0.0142f, 0.1300f, 0.1400f, 0.0055f, 0.0155f),
                new("cab_scan_b", 0.0134f, 0.0444f, 0.1335f, 0.1743f, 0.0001f, 0.0121f),
                new("cab_scan_a", 0.1950f, 0.2016f, 0.1761f, 0.1974f, 0.0018f, 0.0200f),
                new("tape_mon", -0.7732f, -0.4689f, -0.2422f, 0.0230f, -0.0033f, 0.0063f),
            ],
            useSoftAnchors: true
        );

    private static CounterSurface RealTill1CounterViewSurface() =>
        new(
            new CounterZoneBounds(-0.7997f, 0.7997f, -0.3097f, 0.2897f),
            FullMainTillSurface().Obstacles,
            CounterSurface.DefaultLateralClearanceMeters,
            CounterSurface.DefaultVerticalClearanceMeters,
            goodsAnchor: (0.365f, 0.06f),
            baggingAnchor: (0.53f, 0.085f),
            useSoftAnchors: true
        );

    private static MotionSequenceAudit RunSaleSequenceAudit(
        CounterSurface surface,
        ProductFormat[] formats,
        int[]? scanOrder,
        float? rapidCadenceSeconds,
        int? forceReserveLine = null
    )
    {
        using var harness = new CounterRuntimeHarness { RegisterSurface = surface };
        var objects = new GameObject[formats.Length];
        var items = new CounterItem[formats.Length];
        var lines = new CheckoutLine[formats.Length];
        for (int i = 0; i < formats.Length; i++)
        {
            (objects[i], items[i]) = CreateCheckoutProduct(harness, i, formats[i]);
            lines[i] = new CheckoutLine();
        }

        Register register = CreateRegisterWithSession(CheckoutStep.Scanning, lines, items);
        CounterRuntimeHarness.InvokeBegin(register);
        AdvanceFrames(harness, 90);
        if (forceReserveLine is int reserveIdx)
        {
            Vector3 below = new(0f, -10f - reserveIdx, 0f);
            items[reserveIdx].restPos = below;
            harness.SetPose(objects[reserveIdx], below, items[reserveIdx].restRot);
        }

        int propOverlaps = 0;
        int itemCrossings = 0;
        int belowTableFrames = 0;
        const float dt = 1f / 60f;
        int steps = scanOrder?.Length ?? formats.Length;
        for (int step = 0; step < steps; step++)
        {
            int line = scanOrder is not null
                ? scanOrder[step]
                : items
                    .Where(i => !lines[i.line].scanned)
                    .OrderByDescending(static i => i.restPos.y)
                    .First()
                    .line;
            SimulateShippingScan(register, lines, objects[line], items[line]);
            bool waitFull = rapidCadenceSeconds is null || step == steps - 1;
            int maxFrames = waitFull
                ? 240
                : Math.Max(1, (int)MathF.Round(rapidCadenceSeconds!.Value * 60f));
            for (int f = 0; f < maxFrames; f++)
            {
                harness.StepFrame(dt);
                AuditActiveFrame(
                    harness,
                    surface,
                    objects,
                    formats,
                    ref propOverlaps,
                    ref itemCrossings,
                    ref belowTableFrames
                );
                if (waitFull && !AnyHarnessItemMoving(harness, objects))
                {
                    break;
                }
            }
        }

        float maxError = ComputeMaxFinalPoseError(harness, objects, items);
        int scannedCount = lines.Count(static l => l.scanned);
        int activeVisibleCount = CountActiveAboveCounter(harness, objects);
        return new MotionSequenceAudit(
            scannedCount,
            activeVisibleCount,
            propOverlaps,
            itemCrossings,
            belowTableFrames,
            maxError
        );
    }

    private static int CountActiveAboveCounter(CounterRuntimeHarness harness, GameObject[] objects)
    {
        int visible = 0;
        for (int i = 0; i < objects.Length; i++)
        {
            if (harness.IsActive(objects[i]) && harness.PoseOf(objects[i]).Position.y >= -1f)
            {
                visible++;
            }
        }

        return visible;
    }

    private static void AuditActiveFrame(
        CounterRuntimeHarness harness,
        CounterSurface surface,
        GameObject[] objects,
        ProductFormat[] formats,
        ref int propOverlaps,
        ref int itemCrossings,
        ref int belowTableFrames
    )
    {
        var boxes = new System.Collections.Generic.List<CounterBox3D>(objects.Length);
        for (int i = 0; i < objects.Length; i++)
        {
            if (!harness.IsActive(objects[i]))
            {
                continue;
            }

            (Vector3 pos, Quaternion rot) = harness.PoseOf(objects[i]);
            if (pos.y < -1f)
            {
                continue;
            }

            CounterBox3D box = BuildWorldBox(pos, rot, CheckoutSize(formats[i]));
            if (box.MinUp < -0.003f)
            {
                belowTableFrames++;
            }

            for (int p = 0; p < surface.Obstacles.Count; p++)
            {
                if (box.Intersects(surface.Obstacles[p].AsBox3D(), 0.001f))
                {
                    propOverlaps++;
                }
            }

            for (int j = 0; j < boxes.Count; j++)
            {
                if (box.Intersects(boxes[j], 0.001f))
                {
                    itemCrossings++;
                }
            }

            boxes.Add(box);
        }
    }

    private static bool AnyHarnessItemMoving(CounterRuntimeHarness harness, GameObject[] objects)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            CounterMove? move = harness.GetComponent<CounterMove>(objects[i]);
            CounterMovePath? path = harness.GetComponent<CounterMovePath>(objects[i]);
            CounterUnderpassMove? underpass = harness.GetComponent<CounterUnderpassMove>(
                objects[i]
            );
            if (
                (move is not null && harness.IsEnabled(move))
                || (path is not null && harness.IsEnabled(path))
                || (underpass is not null && harness.IsEnabled(underpass))
            )
            {
                return true;
            }
        }

        return false;
    }

    private static float ComputeMaxFinalPoseError(
        CounterRuntimeHarness harness,
        GameObject[] objects,
        CounterItem[] items
    )
    {
        float maxError = 0f;
        for (int i = 0; i < objects.Length; i++)
        {
            if (!harness.IsActive(objects[i]))
            {
                continue;
            }

            float err = Vector3.Distance(harness.PoseOf(objects[i]).Position, items[i].restPos);
            if (err > maxError)
            {
                maxError = err;
            }
        }

        return maxError;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct RevealAudit(
        int OutOfSupportFrames,
        int PropOverlapFrames,
        float MaxHorizontalDriftMeters,
        float MaxTiltDeviationDeg
    );

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct RuntimeUnderpassAudit(
        bool UsedUnderpassMove,
        float PeakDoujinBaseUp,
        float MinCeilingClearanceMeters,
        float FinalStackGapMeters,
        int PropOverlapFrames,
        int OutOfSupportFrames
    );

    private static CounterSurface MainTillSurface() =>
        new(
            new CounterZoneBounds(-0.796f, 0.796f, -0.306f, 0.286f),
            [
                new("CardTerminal_LOD0", 0.052f, 0.140f, -0.27802f, -0.11356f, -0.0035f, 0.1055f),
                new("CashTray_LOD0", 0.2475f, 0.4625f, -0.265f, -0.115f, -0.0035f, 0.0165f),
                new("POS_LOD0", -0.2675f, 0.068f, -0.050f, 0.175f, -0.0035f, 0.38802f),
                new("POS_Screen", -0.252f, 0.052f, 0.05837f, 0.15473f, 0.07408f, 0.28072f),
                new("ScannerStand_LOD0", 0.1478f, 0.2522f, 0.0628f, 0.1672f, -0.0035f, 0.05662f),
                new("Scanner", 0.16823f, 0.23177f, 0.07134f, 0.181f, 0.01532f, 0.1698f),
                new("cab_scan_coil", 0.04194f, 0.19763f, 0.17237f, 0.22139f, -0.0034f, 0.0098f),
                new("Rack_LOD0", 0.4886f, 0.7914f, -0.21102f, -0.050f, -0.0034f, 0.5585f),
                new("RackNotes", 0.515f, 0.765f, -0.0512f, -0.0343f, 0.1315f, 0.5245f),
                new("Printer_LOD0", 0.6645f, 0.8055f, -0.04372f, 0.12393f, -0.0035f, 0.14034f),
                new("cab_prn1", 0.63565f, 0.71624f, -0.04357f, -0.00813f, -0.01187f, 0.01035f),
                new("RegisterBagStand", 0.6208f, 0.8185f, 0.1580f, 0.3008f, 0.0f, 0.045f),
            ],
            useSoftAnchors: true
        );

    private static RevealAudit RunVerticalRevealAudit(
        CounterRuntimeHarness harness,
        Register register,
        CounterSurface surface,
        params (GameObject Go, ProductFormat Format)[] items
    )
    {
        CounterRuntimeHarness.InvokeBegin(register);
        Vector3[] restPositions = items
            .Select(entry => harness.GetComponent<CounterItem>(entry.Go)!.restPos)
            .ToArray();
        int outOfSupport = 0;
        int propOverlaps = 0;
        float maxDrift = 0f;
        float maxTiltDeg = 0f;

        for (int frame = 0; frame <= 60; frame++)
        {
            for (int i = 0; i < items.Length; i++)
            {
                (Vector3 pos, Quaternion rot) = harness.PoseOf(items[i].Go);
                float dx = pos.x - restPositions[i].x;
                float dz = pos.z - restPositions[i].z;
                float drift = MathF.Sqrt(dx * dx + dz * dz);
                if (drift > maxDrift)
                {
                    maxDrift = drift;
                }

                var q = new System.Numerics.Quaternion(rot.x, rot.y, rot.z, rot.w);
                System.Numerics.Vector3 up = System.Numerics.Vector3.Transform(
                    System.Numerics.Vector3.UnitY,
                    q
                );
                float tiltDeg = MathF.Acos(MathF.Min(1f, MathF.Max(-1f, up.Y))) * (180f / MathF.PI);
                if (tiltDeg > maxTiltDeg)
                {
                    maxTiltDeg = tiltDeg;
                }

                CounterBox3D box = BuildWorldBox(pos, rot, ProductFormats.Size(items[i].Format));
                var foot = new CounterZoneBounds(box.MinX, box.MaxX, box.MinY, box.MaxY);
                if (!surface.IsFootprintSupported(foot))
                {
                    outOfSupport++;
                }

                for (int k = 0; k < surface.Obstacles.Count; k++)
                {
                    if (box.Intersects(surface.Obstacles[k].AsBox3D()))
                    {
                        propOverlaps++;
                    }
                }
            }

            harness.StepFrame(1f / 60f);
        }

        return new RevealAudit(outOfSupport, propOverlaps, maxDrift, maxTiltDeg);
    }

    private static RuntimeUnderpassAudit RunRuntimeUnderpassAudit(
        CounterRuntimeHarness harness,
        Register register,
        CheckoutLine[] lines,
        CounterSurface surface,
        GameObject mangaGo,
        CounterItem mangaItem,
        GameObject doujinGo,
        CounterItem doujinItem,
        float elevatedStartUp
    )
    {
        CounterRuntimeHarness.InvokeBegin(register);
        AdvanceFrames(harness, 60);
        SimulateShippingScan(register, lines, mangaGo, mangaItem);
        AdvanceFrames(harness, 60);

        if (elevatedStartUp > 0f)
        {
            (Vector3 pos, Quaternion rot) = harness.PoseOf(doujinGo);
            harness.SetPose(doujinGo, pos + Vector3.up * elevatedStartUp, rot);
        }

        SimulateShippingScan(register, lines, doujinGo, doujinItem);
        CounterUnderpassMove? underpass = harness.GetComponent<CounterUnderpassMove>(doujinGo);
        bool usedUnderpass = underpass is not null && harness.IsEnabled(underpass);

        float peakBase = 0f;
        float minCeiling = float.PositiveInfinity;
        int propOverlaps = 0;
        int outOfSupport = 0;
        Vector3 mangaSize = ProductFormats.Size(ProductFormat.Manga);
        Vector3 doujinSize = ProductFormats.Size(ProductFormat.Doujin);

        for (int frame = 0; frame <= 60; frame++)
        {
            (Vector3 dPos, Quaternion dRot) = harness.PoseOf(doujinGo);
            (Vector3 mPos, Quaternion mRot) = harness.PoseOf(mangaGo);
            CounterBox3D dBox = BuildWorldBox(dPos, dRot, doujinSize);
            CounterBox3D mBox = BuildWorldBox(mPos, mRot, mangaSize);
            if (dBox.MinUp > peakBase)
            {
                peakBase = dBox.MinUp;
            }

            var dFoot = new CounterZoneBounds(dBox.MinX, dBox.MaxX, dBox.MinY, dBox.MaxY);
            if (!surface.IsFootprintSupported(dFoot))
            {
                outOfSupport++;
            }

            for (int k = 0; k < surface.Obstacles.Count; k++)
            {
                if (
                    dBox.Intersects(surface.Obstacles[k].AsBox3D())
                    || mBox.Intersects(surface.Obstacles[k].AsBox3D())
                )
                {
                    propOverlaps++;
                }
            }

            float t = frame / 60f;
            bool overlaps2D =
                MathF.Min(dBox.MaxX, mBox.MaxX) - MathF.Max(dBox.MinX, mBox.MinX) > 0.0001f
                && MathF.Min(dBox.MaxY, mBox.MaxY) - MathF.Max(dBox.MinY, mBox.MinY) > 0.0001f;
            if (overlaps2D && t >= CounterFlightPlanner.UnderpassLiftDuration && t <= 0.30f)
            {
                float clearance = mBox.MinUp - dBox.MaxUp;
                if (clearance < minCeiling)
                {
                    minCeiling = clearance;
                }
            }

            harness.StepFrame(1f / 60f);
        }

        (Vector3 finalDPos, Quaternion finalDRot) = harness.PoseOf(doujinGo);
        (Vector3 finalMPos, Quaternion finalMRot) = harness.PoseOf(mangaGo);
        CounterBox3D finalDBox = BuildWorldBox(finalDPos, finalDRot, doujinSize);
        CounterBox3D finalMBox = BuildWorldBox(finalMPos, finalMRot, mangaSize);
        return new RuntimeUnderpassAudit(
            usedUnderpass,
            peakBase,
            minCeiling,
            finalMBox.MinUp - finalDBox.MaxUp,
            propOverlaps,
            outOfSupport
        );
    }

    private static (float SnapJumpMeters, int CollidingFrames) RunTwoScansAtSixtyHz(
        CounterRuntimeHarness harness,
        Register register,
        CheckoutLine[] lines,
        GameObject figureGo,
        CounterItem figureItem,
        GameObject boxGo,
        CounterItem boxItem,
        float secondScanTime
    )
    {
        const float dt = 1f / 60f;
        SimulateShippingScan(register, lines, figureGo, figureItem);

        int framesBeforeSecond = (int)MathF.Round(secondScanTime * 60f);
        int hits = 0;
        for (int frame = 0; frame < framesBeforeSecond; frame++)
        {
            harness.StepFrame(dt);
            if (
                RuntimeBoxesOverlap(
                    harness,
                    figureGo,
                    ProductFormat.Figure,
                    boxGo,
                    ProductFormat.TcgBox
                )
            )
            {
                hits++;
            }
        }

        Vector3 boxBeforeSecond = harness.PoseOf(boxGo).Position;
        SimulateShippingScan(register, lines, boxGo, boxItem);
        Vector3 boxRightAfterSecond = harness.PoseOf(boxGo).Position;
        float snapJump = Vector3.Distance(boxBeforeSecond, boxRightAfterSecond);

        for (int frame = 0; frame < 60; frame++)
        {
            harness.StepFrame(dt);
            if (
                RuntimeBoxesOverlap(
                    harness,
                    figureGo,
                    ProductFormat.Figure,
                    boxGo,
                    ProductFormat.TcgBox
                )
            )
            {
                hits++;
            }
        }

        return (snapJump, hits);
    }

    private static bool RuntimeBoxesOverlap(
        CounterRuntimeHarness harness,
        GameObject goA,
        ProductFormat formatA,
        GameObject goB,
        ProductFormat formatB
    )
    {
        (Vector3 posA, Quaternion rotA) = harness.PoseOf(goA);
        (Vector3 posB, Quaternion rotB) = harness.PoseOf(goB);
        return BuildWorldBox(posA, rotA, ProductFormats.Size(formatA))
            .Intersects(BuildWorldBox(posB, rotB, ProductFormats.Size(formatB)));
    }

    private static CounterBox3D BuildWorldBox(Vector3 pos, Quaternion rot, Vector3 size)
    {
        var q = new System.Numerics.Quaternion(rot.x, rot.y, rot.z, rot.w);
        var localCenter = new System.Numerics.Vector3(0f, size.y * 0.5f, -size.z * 0.5f);
        var worldCenter =
            new System.Numerics.Vector3(pos.x, pos.y, pos.z)
            + System.Numerics.Vector3.Transform(localCenter, q);
        System.Numerics.Vector3 ax = System.Numerics.Vector3.Transform(
            System.Numerics.Vector3.UnitX * (size.x * 0.5f),
            q
        );
        System.Numerics.Vector3 ay = System.Numerics.Vector3.Transform(
            System.Numerics.Vector3.UnitY * (size.y * 0.5f),
            q
        );
        System.Numerics.Vector3 az = System.Numerics.Vector3.Transform(
            System.Numerics.Vector3.UnitZ * (size.z * 0.5f),
            q
        );
        float ex = MathF.Abs(ax.X) + MathF.Abs(ay.X) + MathF.Abs(az.X);
        float ey = MathF.Abs(ax.Y) + MathF.Abs(ay.Y) + MathF.Abs(az.Y);
        float ez = MathF.Abs(ax.Z) + MathF.Abs(ay.Z) + MathF.Abs(az.Z);
        return new CounterBox3D(
            worldCenter.X - ex,
            worldCenter.X + ex,
            worldCenter.Z - ez,
            worldCenter.Z + ez,
            worldCenter.Y - ey,
            worldCenter.Y + ey
        );
    }
}
