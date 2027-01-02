using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using static DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterBoundsProjection;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class RegisterPeripheralLayout
{
    private const string CounterPrefix = "FX_RegisterCounter_";
    internal const string BagStandName = "RegisterBagStand";
    private const float EdgeMarginTolerance = 1e-4f;
    private const float OverlapTolerance = 0.001f;

    internal enum ShiftGroup
    {
        Unmoved,
        Right,
        Left,
        BagStand,
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct PlannedMove(
        Transform Part,
        ShiftGroup Group,
        float SignedRightMeters,
        Vector3 TargetLocalPosition
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct PartFootprint(
        ShiftGroup Group,
        bool IsCable,
        CounterBox3D Before,
        CounterBox3D After
    );

    private static readonly HashSet<string> RightShortNames = new(StringComparer.Ordinal)
    {
        "Rack.001",
        "Rack",
        "RackNotes",
        "slot_Peg124_0545",
        "slot_Peg124_0640",
        "slot_Peg124_0735",
        "slot_Peg144_0545",
        "slot_Peg144_0640",
        "slot_Peg144_0735",
        "Printer.001",
        "Printer",
        "receipt_printer",
    };

    private static readonly HashSet<string> RightExactNames = new(StringComparer.Ordinal)
    {
        "cab_prn0",
        "cab_prn1",
    };

    private static readonly HashSet<string> LeftShortNames = new(StringComparer.Ordinal)
    {
        "Monitor.001",
        "Monitor",
        "PC_Screen",
        "shop_pc",
        "Keyboard.001",
        "Keyboard",
        "Keycaps",
        "Mouse.001",
        "Mouse",
        "POS.001",
        "POS",
        "POS_Screen",
        "POS_VFD",
        "pos_screen",
        "Scanner",
        "ScannerStand",
        "ScannerStand.001",
        "register_scanner",
        "CardTerminal.001",
        "CardTerminal",
        "Card_Screen",
        "card_terminal",
        "CounterMat.001",
        "CounterMat",
    };

    private static readonly HashSet<string> LeftExactNames = new(StringComparer.Ordinal)
    {
        "cab_kb",
        "cab_mon0",
        "cab_mon1",
        "cab_mouse",
        "tape_mon",
        "cab_pos0",
        "cab_pos1",
        "cab_scan_a",
        "cab_scan_b",
        "cab_scan_coil",
        "cab_scan_plug",
        "cab_card",
    };

    internal static ShiftGroup ClassifyDirectChild(Transform part, Station mat)
    {
        if (ReferenceEquals(part, mat.transform))
        {
            return ShiftGroup.Unmoved;
        }

        string name = part.name;
        if (string.Equals(name, BagStandName, StringComparison.Ordinal))
        {
            return ShiftGroup.BagStand;
        }

        string? stationId = part.TryGetComponent<Station>(out var station)
            ? station.stationId
            : null;
        if (
            string.Equals(stationId, "counter_mat", StringComparison.Ordinal)
            || string.Equals(name, "counter_mat", StringComparison.Ordinal)
            || string.Equals(name, CounterPrefix + "counter_mat", StringComparison.Ordinal)
        )
        {
            return ShiftGroup.Unmoved;
        }

        string shortName = StripPrefix(name);
        if (
            RightExactNames.Contains(name)
            || RightShortNames.Contains(shortName)
            || string.Equals(stationId, "receipt_printer", StringComparison.Ordinal)
        )
        {
            return ShiftGroup.Right;
        }

        if (
            LeftExactNames.Contains(name)
            || LeftShortNames.Contains(shortName)
            || stationId is "shop_pc" or "pos_screen" or "register_scanner" or "card_terminal"
        )
        {
            return ShiftGroup.Left;
        }

        return ShiftGroup.Unmoved;
    }

    internal static List<PlannedMove> PlanDirectChildMoves(
        Transform unit,
        Transform body,
        Station mat,
        Vector3 rightWorld,
        Vector3 clerkWorld,
        (float Min, float Max) widenedTabletopRightSpan
    )
    {
        var moves = new List<PlannedMove>(32);
        Vector3 rightLocal = unit.InverseTransformVector(
            rightWorld * RegisterTabletopProfile.RightGroupShiftMeters
        );
        Vector3 leftLocal = unit.InverseTransformVector(
            rightWorld * RegisterTabletopProfile.LeftGroupShiftMeters
        );

        for (int i = 0; i < unit.childCount; i++)
        {
            Transform part = unit.GetChild(i);
            ShiftGroup group = ClassifyDirectChild(part, mat);
            if (group == ShiftGroup.Unmoved)
            {
                continue;
            }

            float signedRight;
            Vector3 delta;
            if (group == ShiftGroup.BagStand)
            {
                signedRight = ComputeBagStandShift(
                    part,
                    body,
                    rightWorld,
                    clerkWorld,
                    widenedTabletopRightSpan
                );
                if (signedRight <= 1e-5f)
                {
                    continue;
                }

                delta = unit.InverseTransformVector(rightWorld * signedRight);
            }
            else
            {
                signedRight =
                    group == ShiftGroup.Right
                        ? RegisterTabletopProfile.RightGroupShiftMeters
                        : RegisterTabletopProfile.LeftGroupShiftMeters;
                delta = group == ShiftGroup.Right ? rightLocal : leftLocal;
            }

            moves.Add(new PlannedMove(part, group, signedRight, part.localPosition + delta));
        }

        return moves;
    }

    internal static float ComputeBagStandShift(
        Transform bagStand,
        Transform body,
        Vector3 rightWorld,
        Vector3 clerkWorld,
        (float Min, float Max) widenedTabletopRightSpan
    )
    {
        float minAllowed =
            widenedTabletopRightSpan.Min + RegisterTabletopProfile.EdgeMarginMinimumMeters;
        float maxAllowed =
            widenedTabletopRightSpan.Max - RegisterTabletopProfile.EdgeMarginMinimumMeters;
        if (TryMeasureSubtree(bagStand, body.position, rightWorld, clerkWorld) is not { } before)
        {
            return RegisterTabletopProfile.BagStandShiftMeters;
        }

        return ClampBagStandShift(before, minAllowed, maxAllowed);
    }

    private static float ClampBagStandShift(CounterBox3D before, float minAllowed, float maxAllowed)
    {
        float maxShift = Mathf.Max(0f, maxAllowed - before.MaxX);
        float shift = Mathf.Min(RegisterTabletopProfile.BagStandShiftMeters, maxShift);
        return before.MinX + shift >= minAllowed - EdgeMarginTolerance ? shift : 0f;
    }

    internal static bool CanShiftBagStand(
        Transform unit,
        Transform body,
        Station mat,
        Transform bagStand,
        Vector3 rightWorld,
        Vector3 clerkWorld,
        (float Min, float Max) widenedTabletopRightSpan,
        out float shiftMeters
    )
    {
        shiftMeters = ComputeBagStandShift(
            bagStand,
            body,
            rightWorld,
            clerkWorld,
            widenedTabletopRightSpan
        );
        if (shiftMeters <= 1e-5f)
        {
            return false;
        }

        if (TryMeasureSubtree(bagStand, body.position, rightWorld, clerkWorld) is not { } before)
        {
            return true;
        }

        CounterBox3D after = ShiftBoxX(before, shiftMeters);
        for (int i = 0; i < unit.childCount; i++)
        {
            Transform other = unit.GetChild(i);
            if (
                ReferenceEquals(other, bagStand)
                || !other.gameObject.activeInHierarchy
                || IsIgnoredForClearance(other, body, mat)
                || IsCableOrMat(other.name)
            )
            {
                continue;
            }

            if (TryMeasureSubtree(other, body.position, rightWorld, clerkWorld) is not { } box)
            {
                continue;
            }

            if (
                !before.Intersects(box, -OverlapTolerance)
                && after.Intersects(box, -OverlapTolerance)
            )
            {
                shiftMeters = 0f;
                return false;
            }
        }

        return true;
    }

    internal static bool ValidateClearance(
        Transform unit,
        Transform body,
        Station mat,
        Vector3 rightWorld,
        Vector3 clerkWorld,
        (float Min, float Max) widenedTabletopRightSpan
    )
    {
        Vector3 origin = body.position;
        float minAllowed =
            widenedTabletopRightSpan.Min
            + RegisterTabletopProfile.EdgeMarginMinimumMeters
            - EdgeMarginTolerance;
        float maxAllowed =
            widenedTabletopRightSpan.Max
            - RegisterTabletopProfile.EdgeMarginMinimumMeters
            + EdgeMarginTolerance;

        var footprints = new List<PartFootprint>(32);
        for (int i = 0; i < unit.childCount; i++)
        {
            Transform part = unit.GetChild(i);
            if (!part.gameObject.activeInHierarchy || IsIgnoredForClearance(part, body, mat))
            {
                continue;
            }

            if (TryMeasureSubtree(part, origin, rightWorld, clerkWorld) is not { } before)
            {
                continue;
            }

            ShiftGroup group = ClassifyDirectChild(part, mat);
            float shiftR = group switch
            {
                ShiftGroup.Right => RegisterTabletopProfile.RightGroupShiftMeters,
                ShiftGroup.Left => RegisterTabletopProfile.LeftGroupShiftMeters,
                ShiftGroup.BagStand => ClampBagStandShift(before, minAllowed, maxAllowed),
                _ => 0f,
            };
            CounterBox3D after = ShiftBoxX(before, shiftR);
            if (
                group is ShiftGroup.Right or ShiftGroup.Left
                && (after.MinX < minAllowed || after.MaxX > maxAllowed)
            )
            {
                return false;
            }

            footprints.Add(new PartFootprint(group, IsCableOrMat(part.name), before, after));
        }

        return !HasNewCrossGroupOverlap(footprints);
    }

    internal static List<ShelfSlot> CollectMovedShelfSlots(List<PlannedMove> moves)
    {
        var seen = new HashSet<ShelfSlot>();
        var result = new List<ShelfSlot>(6);
        using BufferLease<ShelfSlot> scratch = ComponentBufferPool<ShelfSlot>.Rent();
        for (int i = 0; i < moves.Count; i++)
        {
            scratch.Items.Clear();
            moves[i].Part.GetComponentsInChildren(includeInactive: true, scratch.Items);
            for (int j = 0; j < scratch.Items.Count; j++)
            {
                ShelfSlot slot = scratch.Items[j];
                if (slot != null && seen.Add(slot))
                {
                    result.Add(slot);
                }
            }
        }

        return result;
    }

    private static bool HasNewCrossGroupOverlap(List<PartFootprint> footprints)
    {
        for (int i = 0; i < footprints.Count; i++)
        {
            PartFootprint a = footprints[i];
            if (a.IsCable)
            {
                continue;
            }

            for (int j = i + 1; j < footprints.Count; j++)
            {
                PartFootprint b = footprints[j];
                if (b.IsCable || a.Group == b.Group)
                {
                    continue;
                }

                if (
                    !a.Before.Intersects(b.Before, -OverlapTolerance)
                    && a.After.Intersects(b.After, -OverlapTolerance)
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static CounterBox3D? TryMeasureSubtree(
        Transform root,
        Vector3 origin,
        Vector3 rightWorld,
        Vector3 clerkWorld
    )
    {
        CounterBox3D? combined = null;
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            root.GetComponentsInChildren(includeInactive: false, renderers);
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (
                    r == null
                    || !r.enabled
                    || r is not (MeshRenderer or SkinnedMeshRenderer)
                    || IsDynamicMerchandise(r.transform, root)
                )
                {
                    continue;
                }

                CounterBox3D box = ProjectLocalBounds(
                    r.localBounds,
                    r.transform.localToWorldMatrix,
                    origin,
                    rightWorld,
                    clerkWorld
                );
                combined = Merge(combined, box);
            }
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }

        return combined;
    }

    private static CounterBox3D Merge(CounterBox3D? existing, CounterBox3D next) =>
        existing is { } a
            ? new CounterBox3D(
                Mathf.Min(a.MinX, next.MinX),
                Mathf.Max(a.MaxX, next.MaxX),
                Mathf.Min(a.MinY, next.MinY),
                Mathf.Max(a.MaxY, next.MaxY),
                Mathf.Min(a.MinUp, next.MinUp),
                Mathf.Max(a.MaxUp, next.MaxUp)
            )
            : next;

    private static CounterBox3D ShiftBoxX(CounterBox3D box, float deltaX) =>
        new(box.MinX + deltaX, box.MaxX + deltaX, box.MinY, box.MaxY, box.MinUp, box.MaxUp);

    private static bool IsIgnoredForClearance(Transform part, Transform body, Station mat)
    {
        if (ReferenceEquals(part, body) || ReferenceEquals(part, mat.transform))
        {
            return true;
        }

        string shortName = StripPrefix(part.name);
        return shortName
            is "Front"
                or "Under.001"
                or "Under"
                or "CashDrawer"
                or "cash_drawer"
                or "clerk_stand"
                or "bag_dispenser"
                or "counter_mat";
    }

    private static bool IsCableOrMat(string name)
    {
        string shortName = StripPrefix(name);
        return name.StartsWith("cab_", StringComparison.Ordinal)
            || string.Equals(name, "tape_mon", StringComparison.Ordinal)
            || shortName is "CounterMat.001" or "CounterMat";
    }

    private static bool IsDynamicMerchandise(Transform current, Transform stopAt)
    {
        for (Transform? cursor = current; cursor != null; cursor = cursor.parent)
        {
            if (
                cursor.TryGetComponent<Product>(out _)
                || cursor.TryGetComponent<CounterItem>(out _)
                || cursor.TryGetComponent<GameSpawned>(out _)
            )
            {
                return true;
            }

            if (ReferenceEquals(cursor, stopAt))
            {
                break;
            }
        }

        return false;
    }

    private static string StripPrefix(string name) =>
        name.StartsWith(CounterPrefix, StringComparison.Ordinal)
            ? name.Substring(CounterPrefix.Length)
            : name;
}
