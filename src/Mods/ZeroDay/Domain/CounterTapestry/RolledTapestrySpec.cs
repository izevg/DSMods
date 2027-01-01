using System;

namespace DojinshiShop.ZeroDay.Domain.CounterTapestry;

public static class RolledTapestrySpec
{
    public const float ClothLengthMeters = 0.25f;
    public const float RodProtrusionMeters = 0.010f;
    public const float ClothRadiusMeters = 0.022f;
    public const float DiameterMeters = 2f * ClothRadiusMeters;
    public const float RodRadiusMeters = 0.007f;
    public const int Segments = 24;
    internal const int UvScale = 10_000;

    public static float CounterStackThickness(bool isTapestry, float defaultThicknessZ) =>
        isTapestry ? DiameterMeters : defaultThicknessZ;

    public static (int U0, int V0, int U1, int V1) QuantizeFrontUv(
        float u0,
        float v0,
        float u1,
        float v1
    )
    {
        if (!(u0 >= 0f && v0 >= 0f && u1 <= 1f && v1 <= 1f && u1 > u0 && v1 > v0))
        {
            return (0, 0, UvScale, UvScale);
        }

        int left = Math.Min(Quantize(u0), UvScale - 1);
        int bottom = Math.Min(Quantize(v0), UvScale - 1);
        int right = Quantize(u1);
        int top = Quantize(v1);
        // Keep even a valid span smaller than one quantization step non-degenerate.
        return (left, bottom, Math.Max(left + 1, right), Math.Max(bottom + 1, top));
    }

    private static int Quantize(float value) => (int)Math.Round(value * UvScale);
}
