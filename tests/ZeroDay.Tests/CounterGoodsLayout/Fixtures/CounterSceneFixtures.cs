using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

internal static class CounterSceneFixtures
{
    // Exact data.unity3d main-till flat tabletop vertices inset by 12 mm per side.
    internal static readonly CounterZoneBounds MainTillInsetSupport = new(
        -0.808f + CounterSurface.DefaultEdgeInsetMeters,
        0.808f - CounterSurface.DefaultEdgeInsetMeters,
        -0.318f + CounterSurface.DefaultEdgeInsetMeters,
        0.298f - CounterSurface.DefaultEdgeInsetMeters
    );

    // Exact data.unity3d main-till physical props from Astra diagnosis (OnCounter frame, metres).
    internal static readonly CounterPropObstacle[] MainTillProps =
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
    ];

    internal static CounterSurface MainTillSurface() =>
        new(MainTillInsetSupport, MainTillProps, useSoftAnchors: true);

    internal static CounterSurface ManagedFullPropsSurface() =>
        new(
            new CounterZoneBounds(-0.7997f, 0.7997f, -0.3097f, 0.2897f),
            [
                .. MainTillProps,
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
                new("cab_card", 0.0876f, 0.1064f, -0.1186f, 0.0223f, -0.0121f, 0.0094f),
                new("cab_pos0", -0.0022f, 0.0832f, 0.0282f, 0.0739f, -0.0122f, 0.0104f),
                new("tape_mon", -0.7732f, -0.4689f, -0.2422f, 0.0230f, -0.0033f, 0.0063f),
            ],
            useSoftAnchors: true
        );

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct OracleAudit(
        int PropOverlaps,
        int OutOfSupportCount,
        int ItemOverlaps,
        float WorstPropSeparationMeters
    );

    internal static OracleAudit AuditPlacements(
        IReadOnlyList<CounterPlacement> placements,
        IReadOnlyList<CounterItemSpec> specs,
        CounterSurface surface
    )
    {
        Dictionary<int, CounterItemSpec> specByLine = specs.ToDictionary(static item =>
            item.LineIndex
        );
        int propOverlaps = 0;
        int outOfSupport = 0;
        int itemOverlaps = 0;
        float worstSep = float.PositiveInfinity;
        for (int i = 0; i < placements.Count; i++)
        {
            CounterPlacement p = placements[i];
            CounterBox3D box = CounterFlightPlanner.RestingBox(p);
            if (!AllFourRotatedCornersInside(p, specByLine[p.LineIndex], surface.SupportBounds))
            {
                outOfSupport++;
            }

            for (int k = 0; k < surface.Obstacles.Count; k++)
            {
                CounterPropObstacle prop = surface.Obstacles[k];
                if (box.Intersects(prop.AsBox3D()))
                {
                    propOverlaps++;
                }

                if (prop.OverlapsVertical(box.MinUp, box.MaxUp, surface.VerticalClearance))
                {
                    float sep = PlanarSeparation(box, prop.AsBox3D());
                    if (sep < worstSep)
                    {
                        worstSep = sep;
                    }
                }
            }

            for (int j = 0; j < i; j++)
            {
                if (box.Intersects(CounterFlightPlanner.RestingBox(placements[j])))
                {
                    itemOverlaps++;
                }
            }
        }

        return new OracleAudit(propOverlaps, outOfSupport, itemOverlaps, worstSep);
    }

    internal static bool AllFourRotatedCornersInside(
        CounterPlacement placement,
        CounterItemSpec spec,
        CounterZoneBounds bounds
    )
    {
        float rad = placement.YawDeg * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        float hw = (placement.OnEnd ? spec.Height : spec.Width) * 0.5f;
        float hd = spec.Depth * 0.5f;
        ReadOnlySpan<(float sx, float sy)> signs = [(-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f)];
        for (int i = 0; i < signs.Length; i++)
        {
            float lx = signs[i].sx * hw;
            float ly = signs[i].sy * hd;
            float wx = placement.CenterX + lx * cos - ly * sin;
            float wy = placement.CenterY + lx * sin + ly * cos;
            if (
                wx < bounds.MinX - 1e-5f
                || wx > bounds.MaxX + 1e-5f
                || wy < bounds.MinY - 1e-5f
                || wy > bounds.MaxY + 1e-5f
            )
            {
                return false;
            }
        }

        return true;
    }

    internal static float PlanarSeparation(CounterBox3D a, CounterBox3D b)
    {
        float dx = MathF.Max(a.MinX - b.MaxX, b.MinX - a.MaxX);
        float dy = MathF.Max(a.MinY - b.MaxY, b.MinY - a.MaxY);
        return MathF.Max(dx, dy);
    }
}
