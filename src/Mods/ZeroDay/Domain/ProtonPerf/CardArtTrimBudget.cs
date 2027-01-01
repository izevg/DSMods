using System;

namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

public static class CardArtTrimBudget
{
    public const float OriginalIdleSeconds = 5f;
    public const float DefaultIdleSeconds = 20f;

    // Leave room for firmware and OS reservations on machines with 32 GiB installed.
    public const int PlentifulMemoryMiB = 28 * 1024;
    public const int CardsPerStep = 1;

    public static float IdleSeconds(int systemMemoryMiB, float configuredSeconds)
    {
        if (systemMemoryMiB < PlentifulMemoryMiB || float.IsNaN(configuredSeconds))
        {
            return OriginalIdleSeconds;
        }

        return Math.Clamp(configuredSeconds, OriginalIdleSeconds, 60f);
    }
}
