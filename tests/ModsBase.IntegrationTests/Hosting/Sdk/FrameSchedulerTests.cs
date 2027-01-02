using System.Diagnostics;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Scheduling;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk;

public sealed class FrameSchedulerTests
{
    [Fact]
    public void BudgetExhaustionReturnsBusyUntilNextFrameAndCancelRemovesParticipant()
    {
        int frame = 1;
        long ticks = 0;
        long msToTicks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);

        var host = new FrameScheduler(
            frameBudgetMs: 1.0,
            getFrame: () => frame,
            getTimestamp: () => ticks
        );
        using var scope = new TeardownScope();
        IScheduler scheduler = host.CreateScoped("org.example", scope, static () => true);
        var jobA = new NamespacedId("org.example", "job-a");
        var jobB = new NamespacedId("org.example", "job-b");

        int runsA = 0;
        PortStatus first = scheduler.TryRun(
            jobA,
            minimumMs: 0.2,
            granted =>
            {
                runsA++;
                ticks += msToTicks(1.2);
                return false;
            }
        );
        PortStatus secondSameFrame = scheduler.TryRun(jobB, minimumMs: 0.2, _ => true);

        frame = 2;
        scheduler.Cancel(jobA);
        int runsB = 0;
        PortStatus nextFrameB = scheduler.TryRun(
            jobB,
            minimumMs: 0.2,
            _ =>
            {
                runsB++;
                ticks += msToTicks(0.1);
                return true;
            }
        );

        Assert.Equal(PortStatus.Ready, first);
        Assert.Equal(1, runsA);
        Assert.Equal(PortStatus.Busy, secondSameFrame);
        Assert.Equal(PortStatus.Ready, nextFrameB);
        Assert.Equal(1, runsB);
        Assert.Equal(PortStatus.Invalid, scheduler.TryRun(default, 0.1, _ => true));
        Assert.Equal(PortStatus.Invalid, scheduler.TryRun(jobB, double.NaN, _ => true));
    }

    [Fact]
    public void TenThousandCompletedAndCancelledJobsRetainConstantCallbacksAndZeroActiveEntries()
    {
        int frame = 1;
        long ticks = 0;
        var host = new FrameScheduler(
            frameBudgetMs: 1.0,
            getFrame: () => frame,
            getTimestamp: () => ticks
        );
        using var scope = new TeardownScope();
        IScheduler scheduler = host.CreateScoped("org.example", scope, static () => true);

        for (int i = 0; i < 10_000; i++)
        {
            frame++;
            var job = new NamespacedId("org.example", $"job-{i}");
            if ((i & 1) == 0)
            {
                PortStatus status = scheduler.TryRun(job, minimumMs: 0.1, static _ => true);
                Assert.Equal(PortStatus.Ready, status);
            }
            else
            {
                PortStatus status = scheduler.TryRun(job, minimumMs: 0.1, static _ => false);
                Assert.Equal(PortStatus.Ready, status);
                scheduler.Cancel(job);
            }
        }

        Assert.Equal(0, host.ActiveEntryCount);
        Assert.Equal(1, scope.PendingCount);
    }
}
