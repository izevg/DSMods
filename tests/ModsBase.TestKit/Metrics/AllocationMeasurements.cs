using System;

namespace DojinshiShop.ModsBase.TestKit.Metrics;

internal static class AllocationMeasurements
{
    internal static long MeasureWarmedMinimum(Action action)
    {
        Repeat(action);
        long min = long.MaxValue;
        for (int sample = 0; sample < 3; sample++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Repeat(action);
            min = Math.Min(min, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return min;
    }

    private static void Repeat(Action action)
    {
        for (int index = 0; index < 1024; index++)
        {
            action();
        }
    }
}
