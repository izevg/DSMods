using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public enum CounterItemKind
{
    UprightBox,
    FlatBase,
    FlatStackable,
    RolledScroll,
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterZoneBounds(float MinX, float MaxX, float MinY, float MaxY)
{
    public const float GapMeters = 0.008f;

    public float MinX { get; } = MinX;

    public float MaxX { get; } = MaxX;

    public float MinY { get; } = MinY;

    public float MaxY { get; } = MaxY;

    public static CounterZoneBounds Unscanned =>
        new(0.052f, Bagging.MinX - GapMeters, -0.20f, 0.28f);

    public static CounterZoneBounds Bagging => new(0.475f, 0.675f, -0.12f, 0.28f);

    public bool Contains(CounterZoneBounds other) =>
        MinX <= other.MinX && MaxX >= other.MaxX && MinY <= other.MinY && MaxY >= other.MaxY;

    public bool Intersects(CounterZoneBounds other, float gap = 0f) =>
        MaxX + gap > other.MinX
        && other.MaxX + gap > MinX
        && MaxY + gap > other.MinY
        && other.MaxY + gap > MinY;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterItemSpec(
    int LineIndex,
    CounterItemKind Kind,
    float Width,
    float Depth,
    float Height,
    bool CanStandOnEnd = false
)
{
    public int LineIndex { get; } = LineIndex;

    public CounterItemKind Kind { get; } = Kind;

    public float Width { get; } = Width;

    public float Depth { get; } = Depth;

    public float Height { get; } = Height;

    public bool CanStandOnEnd { get; } = CanStandOnEnd;

    public static CounterItemSpec RolledTapestry(int lineIndex) =>
        new(lineIndex, CounterItemKind.RolledScroll, 0.044f, 0.270f, 0.044f);

    internal bool HasPhysicalDimensions =>
        IsPositiveFinite(Width) && IsPositiveFinite(Depth) && IsPositiveFinite(Height);

    private static bool IsPositiveFinite(float value) => value > 0f && !float.IsInfinity(value);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterPlacement
{
    private readonly CounterItemSpec _item;

    internal CounterPlacement(
        CounterItemSpec item,
        (float X, float Y, float Up) center,
        float yaw,
        (float Width, float Depth) footprint,
        bool onEnd = false
    )
    {
        _item = item;
        (CenterX, CenterY, BaseUp) = center;
        YawDeg = yaw;
        OnEnd = onEnd;
        (FootprintW, FootprintD) = footprint;
    }

    public int LineIndex => _item.LineIndex;

    public float CenterX { get; }

    public float CenterY { get; }

    public float BaseUp { get; }

    public float YawDeg { get; }

    public bool Upright => _item.Kind == CounterItemKind.UprightBox;

    public bool OnEnd { get; }

    public float FootprintW { get; }

    public float FootprintD { get; }

    public float Height => OnEnd ? _item.Width : _item.Height;

    public float TopUp => BaseUp + Height;

    internal float ItemWidth => _item.Width;

    internal float ItemDepth => _item.Depth;

    internal float ItemHeight => _item.Height;

    public CounterZoneBounds Footprint =>
        new(
            CenterX - FootprintW / 2f,
            CenterX + FootprintW / 2f,
            CenterY - FootprintD / 2f,
            CenterY + FootprintD / 2f
        );

    internal CounterPlacement AtCenter(float x, float y) =>
        new(_item, (x, y, BaseUp), YawDeg, (FootprintW, FootprintD), OnEnd);

    internal CounterPlacement AtBase(float baseUp) =>
        new(_item, (CenterX, CenterY, baseUp), YawDeg, (FootprintW, FootprintD), OnEnd);

    public static CounterPlacement FromPose(
        CounterItemSpec item,
        float centerX,
        float centerY,
        float baseUp,
        float yawDeg,
        bool onEnd = false
    )
    {
        float radians = yawDeg * (System.MathF.PI / 180f);
        float cos = System.MathF.Abs(System.MathF.Cos(radians));
        float sin = System.MathF.Abs(System.MathF.Sin(radians));
        float width = onEnd ? item.Height : item.Width;
        return new CounterPlacement(
            item,
            (centerX, centerY, baseUp),
            yawDeg,
            (width * cos + item.Depth * sin, width * sin + item.Depth * cos),
            onEnd
        );
    }
}
