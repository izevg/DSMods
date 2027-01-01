namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

public static class StockPumpBudget
{
    public static double ChargePumpMs(double budgetUsed, double phasePumpMs, bool sliceActive) =>
        sliceActive ? budgetUsed + phasePumpMs : budgetUsed;

    public static double ComputeLiveSpentMs(double budgetUsed, double clockElapsedMs) =>
        budgetUsed + (clockElapsedMs > 0d ? clockElapsedMs : 0d);

    // Guard live Spent (recorded budgetUsed + running Tick clock) for sliced non-finish starts
    // so a same-tick completion cannot reopen an already overspent frame, while a quiet frame
    // (liveSpentMs < budgetMs) still falls through to vanilla's oversized first-start admission.
    public static bool BlocksStart(
        double liveSpentMs,
        double budgetMs,
        bool sliceActive,
        bool finish
    ) => sliceActive && !finish && liveSpentMs >= budgetMs;
}
