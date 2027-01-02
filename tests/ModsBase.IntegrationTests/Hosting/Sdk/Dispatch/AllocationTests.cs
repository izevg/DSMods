using System;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk.Dispatch;

public sealed class AllocationTests
{
    private readonly record struct HotTick(int Frame);

    [Fact]
    public void WarmedEventBusAndCompiledPipelineAllocateZeroBytesAcrossTenThousandInvocations()
    {
        using var scope = new TeardownScope();
        var eventBus = new EventBus(null);
        IEventBus bus = eventBus.CreateScoped(
            0,
            "org.bench",
            "m1",
            scope,
            static () => true,
            typeof(AllocationTests).Assembly
        );
        int observed = 0;
        bus.Subscribe<HotTick>(
            EventPriority.Normal,
            (in HotTick tick, in EventOutcome _) =>
            {
                observed += tick.Frame;
                return default;
            }
        );

        var pipelineRegistry = new PipelineRegistry(null);
        IPipelineRegistry pipelines = pipelineRegistry.CreateScoped(
            0,
            "org.bench",
            "m1",
            scope,
            static () => true
        );
        IPipeline<int, int> pipe = pipelines.Define(
            new PipelineKey<int, int>(new NamespacedId("org.bench", "hot-pipe")),
            static value => value + 1
        );
        pipe.Add(EventPriority.Highest, static (value, next) => next(value + 2));
        pipe.Add(EventPriority.Low, static (value, next) => next(value) * 2);

        // Warmup JIT and caches before measuring.
        for (int i = 0; i < 64; i++)
        {
            bus.Publish(new HotTick(i));
            _ = pipe.Invoke(i);
        }

        long eventBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            bus.Publish(new HotTick(1));
        }

        long eventAllocated = GC.GetAllocatedBytesForCurrentThread() - eventBefore;

        int sum = 0;
        long pipeBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            sum += pipe.Invoke(3);
        }

        long pipeAllocated = GC.GetAllocatedBytesForCurrentThread() - pipeBefore;

        Assert.True(observed >= 10_000);
        Assert.Equal(10_000 * ((3 + 2 + 1) * 2), sum);
        Assert.Equal(0L, eventAllocated);
        Assert.Equal(0L, pipeAllocated);
    }
}
