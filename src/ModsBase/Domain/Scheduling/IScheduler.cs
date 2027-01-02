using DojinshiShop.ModsBase.Domain.Sdk;

namespace DojinshiShop.ModsBase.Domain.Scheduling;

public delegate bool FrameStep(double grantedMs);

public interface IScheduler
{
    PortStatus TryRun(NamespacedId job, double minimumMs, FrameStep step);

    void Cancel(NamespacedId job);
}
