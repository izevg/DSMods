using System;
using DojinshiShop.ZeroDay.Domain.FloorPlan;
using Hshop.Game.Depth;
using Bounds = (float X0, float Y0, float X1, float Y1);

namespace DojinshiShop.ZeroDay.Contexts.FloorPlan;

internal static class FloorPlanSafeAreas
{
    internal static void Normalize(FloorPlanData data, bool landing, bool doorways, bool shopFront)
    {
        if (landing)
        {
            NormalizeLanding(data);
        }
        if (doorways)
        {
            NormalizeDoorways(data);
        }
        if (shopFront)
        {
            PlanKeepOut? glass = data.keepOuts?.Find(static k =>
                k is { name: "shop front", level: "1F", walls: true, door: false }
            );
            if (glass != null)
            {
                SetBounds(glass, SafeAreaNormalizer.NormalizeShopFront(ToBounds(glass.Rect)));
            }
        }
    }

    private static void NormalizeLanding(FloorPlanData data)
    {
        PlanArea? landing = data.areas?.Find(static a =>
            a is { name: "2F landing", level: "2F", place: false }
        );
        PlanArea? middle = data.areas?.Find(static a => a is { name: "2F middle", level: "2F" });
        PlanArea? front = data.areas?.Find(static a => a is { name: "2F front", level: "2F" });
        PlanKeepOut? keepOut = FindDoor(data, "2F landing", "2F");
        PlanPoint? access = FindEntrance(data, "landing", "2F");

        if (landing == null || middle == null || front == null || keepOut == null || access == null)
        {
            return;
        }

        if (
            SafeAreaNormalizer.NormalizeLanding(
                ToBounds(landing.Rect),
                ToBounds(middle.Rect),
                ToBounds(front.Rect),
                ToBounds(keepOut.Rect),
                (access.x, access.y)
            ) is
            { } normalized
        )
        {
            (landing.x0, landing.y0, landing.x1, landing.y1) = normalized.Area;
            // ClearForStage treats minStage > 1 as a trigger for aisle repacking.
            SetBounds(keepOut, normalized.KeepOut);
        }
    }

    private static void NormalizeDoorways(FloorPlanData data)
    {
        PlanKeepOut? front = FindDoor(data, "front door", "1F");
        PlanKeepOut? street = FindDoor(data, "street door", "1F");
        PlanPoint? frontAccess = FindEntrance(data, "front door", "1F");
        PlanPoint? streetAccess = FindEntrance(data, "street", "1F");

        if (front == null || street == null || frontAccess == null || streetAccess == null)
        {
            return;
        }

        if (
            SafeAreaNormalizer.NormalizeDoorways(
                ToBounds(front.Rect),
                ToBounds(street.Rect),
                (frontAccess.x, frontAccess.y),
                (streetAccess.x, streetAccess.y)
            ) is
            { } normalized
        )
        {
            SetBounds(front, normalized.Front);
            SetBounds(street, normalized.Street);
        }
    }

    private static PlanKeepOut? FindDoor(FloorPlanData data, string name, string level)
    {
        return data.keepOuts?.Find(k =>
            k is { door: true, walls: false }
            && string.Equals(k.name, name, StringComparison.Ordinal)
            && string.Equals(k.level, level, StringComparison.Ordinal)
        );
    }

    private static PlanPoint? FindEntrance(FloorPlanData data, string name, string level)
    {
        return data.access?.Find(p =>
            p is { entrance: true }
            && string.Equals(p.name, name, StringComparison.Ordinal)
            && string.Equals(p.level, level, StringComparison.Ordinal)
        );
    }

    private static Bounds ToBounds(PRect rect)
    {
        return (rect.x0, rect.y0, rect.x1, rect.y1);
    }

    private static void SetBounds(PlanKeepOut keepOut, Bounds bounds)
    {
        (keepOut.x0, keepOut.y0, keepOut.x1, keepOut.y1) = bounds;
    }
}
