using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering;

public static class ShadowAtlasPolicy
{
    public static int Atlas(int authored, int occupiedTiles, bool known) =>
        authored > 4096 && known && occupiedTiles is >= 0 and <= 64 ? 4096 : authored;

    public static int Tiles(int resolution, bool point)
    {
        if (resolution <= 0 || resolution > 8192)
        {
            return int.MaxValue;
        }

        int squares = 1;
        while (512 * squares < resolution)
        {
            squares *= 2;
        }

        return squares * squares * (point ? 6 : 1);
    }

    public static int Tier(int current, float distance, bool highAvailable)
    {
        if (highAvailable && distance <= (current == 2 ? 3.25f : 2.5f))
        {
            return 2;
        }

        return distance <= (current >= 1 ? 6.25f : 5.5f) ? 1 : 0;
    }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ShadowTierHistory(int Tier, int Pending, float Since, float Seen)
{
    public int Tier { get; } = Tier;
    public int Pending { get; } = Pending;
    public float Since { get; } = Since;
    public float Seen { get; } = Seen;

    public static ShadowTierHistory Select(
        ShadowTierHistory? previous,
        float distance,
        bool allowHigh,
        float now
    )
    {
        if (previous is not { } old || now - old.Seen > 1f)
        {
            int first = ShadowAtlasPolicy.Tier(-1, distance, allowHigh);
            return new(first, first, now, now);
        }

        int desired = ShadowAtlasPolicy.Tier(old.Tier, distance, allowHigh);
        float since = old.Pending == desired ? old.Since : now;
        bool wait = desired < old.Tier && (allowHigh || old.Tier != 2) && now - since < 0.5f;
        return new(wait ? old.Tier : desired, desired, since, now);
    }
}
