using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.Portals;

[StructLayout(LayoutKind.Auto)]
public readonly record struct PortalView(bool Street, bool Stairs, bool Boundary)
{
    public bool Street { get; } = Street;
    public bool Stairs { get; } = Stairs;
    public bool Boundary { get; } = Boundary;
}

public static class ShopPortals
{
    // PlanSpace (x, y, h) maps to world (-x, h, -y).
    private static readonly VisibilityBox s_shopfront = World(
        0.25f,
        6.35f,
        0.1f,
        1.6f,
        0.07f,
        2.55f
    );
    private static readonly VisibilityBox s_annexGlass = World(
        6.85f,
        10.75f,
        0.2f,
        0.3f,
        0.07f,
        2.61f
    );
    private static readonly VisibilityBox s_annexPassage = World(
        6.4f,
        6.85f,
        2.8f,
        6.6f,
        0.05f,
        2.9f
    );
    private static readonly VisibilityBox s_stairs = World(5.2f, 6.4f, 5.5f, 11.8f, 0.05f, 4.9f);
    private static readonly VisibilityBox s_backDoor = World(
        2.6f,
        3.8f,
        10.8f,
        11.96f,
        0.1f,
        2.146f
    );
    private static readonly VisibilityBox s_upperWindow = World(1.6f, 5f, 0.10f, 0.3f, 3.9f, 5.5f);
    private static readonly VisibilityBox s_backBay = World(0.2f, 5.3f, 9.4f, 13.1f, 3.3f, 5.6f);

    public static PortalView Evaluate(
        ReadOnlySpan<Plane> view,
        Vector3 eye,
        bool annex,
        bool upstairs,
        float margin
    )
    {
        bool stairs = MathF.Abs(eye.Y - 2.9f) <= 0.35f || Visible(view, eye, s_stairs, margin);
        bool street =
            Visible(view, eye, s_shopfront, margin)
            || Visible(view, eye, s_backDoor, margin)
            || (
                annex
                && (
                    Visible(view, eye, s_annexGlass, margin)
                    || Visible(view, eye, s_annexPassage, margin)
                )
            )
            || (
                upstairs
                && (
                    Visible(view, eye, s_upperWindow, margin)
                    || Visible(view, eye, s_backBay, margin)
                )
            );
        return new(street, stairs, street || stairs);
    }

    private static bool Visible(
        ReadOnlySpan<Plane> view,
        Vector3 eye,
        VisibilityBox portal,
        float margin
    ) =>
        portal.DistanceSquared(eye) <= 1.5f * 1.5f
        || VisibilityGeometry.Intersects(view, portal, margin);

    private static VisibilityBox World(
        float x0,
        float x1,
        float y0,
        float y1,
        float h0,
        float h1
    ) => new(new(-x1, h0, -y1), new(-x0, h1, -y0));
}
