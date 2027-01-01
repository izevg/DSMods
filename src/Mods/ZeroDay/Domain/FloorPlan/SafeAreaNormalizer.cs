using Bounds = (float X0, float Y0, float X1, float Y1);
using Point = (float X, float Y);

namespace DojinshiShop.ZeroDay.Domain.FloorPlan;

public static class SafeAreaNormalizer
{
    public static (Bounds Area, Bounds KeepOut)? NormalizeLanding(
        Bounds area,
        Bounds middle,
        Bounds front,
        Bounds keepOut,
        Point access
    )
    {
        Bounds landing = (5.30f, 5.60f, 6.40f, 6.92f);
        Bounds clear = (landing.X0, landing.Y0, landing.X1, 6.90f);

        // Extend only the known landing and confirm the adjoining floor still meets it.
        if (
            (area != (5.35f, 5.60f, 6.40f, 6.92f) && area != landing)
            || middle != (0.20f, 5.60f, 5.30f, 9.40f)
            || front != (0.20f, 0.20f, 6.40f, 5.60f)
            || !FitsWithin(clear, keepOut)
            || !ContainsPoint(clear, access)
        )
        {
            return null;
        }

        return (landing, clear);
    }

    public static (Bounds Front, Bounds Street)? NormalizeDoorways(
        Bounds front,
        Bounds street,
        Point frontAccess,
        Point streetAccess
    )
    {
        const float center = 2.30f;
        // The stock street keep-out ends at x=3.10, limiting how far a symmetric pair can extend.
        Bounds inside = (1.50f, 0.20f, 3.10f, 1.40f);
        Bounds outside = (inside.X0, -2.00f, inside.X1, -0.04f);
        if (
            frontAccess.X != center
            || streetAccess.X != center
            || !ContainsPoint(inside, frontAccess)
            || !ContainsPoint(outside, streetAccess)
            || !FitsWithin(inside, front)
            || !FitsWithin(outside, street)
        )
        {
            return null;
        }

        return (inside, outside);
    }

    public static Bounds NormalizeShopFront(Bounds keepOut)
    {
        Bounds clear = (0.20f, 0.20f, 6.40f, 0.50f);
        return FitsWithin(clear, keepOut) ? clear : keepOut;
    }

    private static bool FitsWithin(Bounds inner, Bounds outer)
    {
        return inner.X0 >= outer.X0
            && inner.Y0 >= outer.Y0
            && inner.X1 <= outer.X1
            && inner.Y1 <= outer.Y1;
    }

    private static bool ContainsPoint(Bounds bounds, Point point)
    {
        return point.X > bounds.X0
            && point.X < bounds.X1
            && point.Y > bounds.Y0
            && point.Y < bounds.Y1;
    }
}
