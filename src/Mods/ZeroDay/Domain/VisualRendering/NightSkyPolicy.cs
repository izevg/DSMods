using System;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering;

public static class NightSkyPolicy
{
    public static float NightWeight(float minute)
    {
        if (!float.IsFinite(minute))
        {
            return 0f;
        }

        minute %= 1440f;
        if (minute < 0f)
        {
            minute += 1440f;
        }

        // These are the two shipping night-palette blend segments.
        float ramp =
            minute < 322f
                ? Math.Clamp((322f - minute) / (322f - 270f), 0f, 1f)
                : Math.Clamp((minute - 1142f) / (1230f - 1142f), 0f, 1f);
        return ramp * ramp * (3f - 2f * ramp);
    }

    public static float Exposure(float authored, float nightWeight) =>
        authored * (1f - 0.84f * nightWeight);

    public static float HdriAmount(float authored, float nightWeight) =>
        authored * (1f - 0.90f * nightWeight);
}
