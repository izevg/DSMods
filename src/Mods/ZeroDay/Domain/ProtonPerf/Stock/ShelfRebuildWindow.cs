using System;

namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

public sealed class ShelfRebuildWindow
{
    public const double MaxWaitSeconds = 1.2;

    private bool pending;
    private double firstChange;
    private double lastChange;

    public void RecordChange(double now)
    {
        if (!pending)
        {
            firstChange = now;
            pending = true;
        }

        lastChange = now;
    }

    public bool ShouldWait(double now, double quietSeconds)
    {
        return pending
            && quietSeconds > 0
            && now < Math.Min(lastChange + quietSeconds, firstChange + MaxWaitSeconds);
    }

    public void Reset()
    {
        pending = false;
    }
}
