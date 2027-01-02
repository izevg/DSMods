using System;
using System.Collections.Generic;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Pipelines;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk.Dispatch;

public sealed class PipelineTests
{
    [Fact]
    public void DecoratorsExecuteInPriorityOrderAndIsolatePreNextPostNextSkipAndDoubleNextFaults()
    {
        using var log = new ManualLogSource("pipeline-tests");
        using var scope = new TeardownScope();
        var registry = new PipelineRegistry(log);
        IPipelineRegistry owner = registry.CreateScoped(
            0,
            "org.owner",
            "m1",
            scope,
            static () => true
        );
        var key = new PipelineKey<int, int>(new NamespacedId("org.owner", "quote"));
        var order = new List<string>();
        int terminalCalls = 0;

        IPipeline<int, int> pipeline = owner.Define(
            key,
            input =>
            {
                terminalCalls++;
                order.Add("terminal");
                return input * 2;
            }
        );

        Assert.Equal(PortStatus.Invalid, pipeline.Add(EventPriority.Monitor, (x, next) => next(x)));
        Assert.Equal(
            PortStatus.Ready,
            pipeline.Add(
                EventPriority.Highest,
                (x, next) =>
                {
                    order.Add("high-enter");
                    int result = next(x + 1);
                    order.Add("high-exit");
                    return result + 10;
                }
            )
        );
        Assert.Equal(
            PortStatus.Ready,
            pipeline.Add(
                EventPriority.Low,
                (x, next) =>
                {
                    order.Add("low-enter");
                    int result = next(x);
                    order.Add("low-exit");
                    return result + 1;
                }
            )
        );

        int value = pipeline.Invoke(5);

        Assert.Equal((5 + 1) * 2 + 1 + 10, value);
        Assert.Equal(["high-enter", "low-enter", "terminal", "low-exit", "high-exit"], order);
        Assert.Equal(1, terminalCalls);

        VerifyFaultRecovery(owner);
    }

    private static void VerifyFaultRecovery(IPipelineRegistry owner)
    {
        int calls = 0;
        IPipeline<int, int> preFault = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "prefault")),
            x =>
            {
                calls++;
                return x + 100;
            }
        );
        preFault.Add(
            EventPriority.Highest,
            (_, _) => throw new InvalidOperationException("before")
        );
        preFault.Add(EventPriority.Normal, (x, _) => x);
        preFault.Add(
            EventPriority.Low,
            (x, next) =>
            {
                _ = next(x);
                return next(x);
            }
        );

        int recovered = preFault.Invoke(7);
        int second = preFault.Invoke(7);

        Assert.Equal(107, recovered);
        Assert.Equal(107, second);
        Assert.Equal(2, calls);

        IPipeline<int, int> terminalThrows = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "terminal-throws")),
            _ => throw new FormatException("terminal boom")
        );
        terminalThrows.Add(
            EventPriority.Normal,
            (x, next) =>
            {
                try
                {
                    return next(x);
                }
                catch (FormatException)
                {
                    return 999;
                }
            }
        );

        Assert.Throws<FormatException>(() => terminalThrows.Invoke(1));
    }

    [Fact]
    public void SkippedNextAndPreNextThrowNeverRetryOrSwallowTerminalException()
    {
        using var scope = new TeardownScope();
        var registry = new PipelineRegistry(null);
        IPipelineRegistry owner = registry.CreateScoped(
            0,
            "org.owner",
            "m1",
            scope,
            static () => true
        );

        int skipTerminalCalls = 0;
        IPipeline<int, int> skipWithThrow = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "skip-throw")),
            _ =>
            {
                skipTerminalCalls++;
                throw new FormatException("terminal-once");
            }
        );
        skipWithThrow.Add(
            EventPriority.Highest,
            (x, next) =>
            {
                try
                {
                    return next(x);
                }
                catch (FormatException)
                {
                    return 999;
                }
            }
        );
        skipWithThrow.Add(EventPriority.Normal, (x, _) => x);

        FormatException skipEx = Assert.Throws<FormatException>(() => skipWithThrow.Invoke(5));
        Assert.Equal("terminal-once", skipEx.Message);
        Assert.Equal(1, skipTerminalCalls);

        int preThrowCalls = 0;
        IPipeline<int, int> preThrow = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "pre-throw")),
            _ =>
            {
                preThrowCalls++;
                throw new FormatException("terminal-pre");
            }
        );
        preThrow.Add(EventPriority.Normal, (_, _) => throw new InvalidOperationException("before"));

        FormatException preEx = Assert.Throws<FormatException>(() => preThrow.Invoke(5));
        Assert.Equal("terminal-pre", preEx.Message);
        Assert.Equal(1, preThrowCalls);
    }

    [Fact]
    public void PostNextThrowAndSwallowedDoubleNextDisableDecoratorAndKeepInnerResult()
    {
        using var scope = new TeardownScope();
        var registry = new PipelineRegistry(null);
        IPipelineRegistry owner = registry.CreateScoped(
            0,
            "org.owner",
            "m1",
            scope,
            static () => true
        );

        int postCalls = 0;
        int doubleNextRuns = 0;
        IPipeline<int, int> postFault = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "post-fault")),
            x =>
            {
                postCalls++;
                return x + 50;
            }
        );
        postFault.Add(
            EventPriority.Highest,
            (x, next) =>
            {
                doubleNextRuns++;
                int first = next(x);
                try
                {
                    _ = next(x);
                }
                catch (InvalidOperationException)
                {
                    // Decorator attempts to swallow double-next rejection and tamper with result.
                }

                return first + 999;
            }
        );
        postFault.Add(
            EventPriority.Low,
            (x, next) =>
            {
                _ = next(x);
                throw new InvalidOperationException("after-next");
            }
        );

        Assert.Equal(57, postFault.Invoke(7));
        Assert.Equal(57, postFault.Invoke(7));
        Assert.Equal(2, postCalls);
        Assert.Equal(1, doubleNextRuns);
    }

    [Fact]
    public void EscapedNextDelegateFromSkippedInnerDecoratorCannotReExecuteTerminal()
    {
        using var scope = new TeardownScope();
        var registry = new PipelineRegistry(null);
        IPipelineRegistry owner = registry.CreateScoped(
            0,
            "org.owner",
            "m1",
            scope,
            static () => true
        );

        int terminalCalls = 0;
        PipelineNext<int, int>? escapedNext = null;
        InvalidOperationException? escapedError = null;
        IPipeline<int, int> pipe = owner.Define(
            new PipelineKey<int, int>(new NamespacedId("org.owner", "escaped-next")),
            x =>
            {
                terminalCalls++;
                return x;
            }
        );
        pipe.Add(
            EventPriority.Highest,
            (x, next) =>
            {
                int inner = next(x);
                try
                {
                    return inner + escapedNext!(x);
                }
                catch (InvalidOperationException error)
                {
                    escapedError = error;
                    return inner;
                }
            }
        );
        pipe.Add(
            EventPriority.Normal,
            (x, next) =>
            {
                escapedNext = next;
                return x;
            }
        );

        int result = pipe.Invoke(7);
        Assert.Equal(7, result);
        Assert.Equal(1, terminalCalls);
        Assert.NotNull(escapedError);
        Assert.Throws<InvalidOperationException>(() => escapedNext!(7));
        Assert.Equal(1, terminalCalls);
    }

    [Fact]
    public void CachedDecoratorViewIsInvalidatedWhenDefiningContextClosesAndEvenAfterRedefinition()
    {
        var registry = new PipelineRegistry(null);
        var key = new PipelineKey<int, int>(new NamespacedId("org.owner", "pricing"));

        bool owner1Open = true;
        var owner1Scope = new TeardownScope();
        IPipelineRegistry owner1 = registry.CreateScoped(
            0,
            "org.owner",
            "m1",
            owner1Scope,
            () => owner1Open
        );
        owner1.Define(key, static x => x);

        using var consumerScope = new TeardownScope();
        IPipelineRegistry consumer = registry.CreateScoped(
            1,
            "org.consumer",
            "c1",
            consumerScope,
            static () => true
        );
        IDecorators<int, int> staleView = consumer.For(key);

        owner1Open = false;
        owner1Scope.Dispose();

        Assert.Equal(
            PortStatus.Missing,
            staleView.Add(EventPriority.Normal, static (x, next) => next(x) + 1)
        );
        Assert.Equal(
            PortStatus.Missing,
            consumer.For(key).Add(EventPriority.Normal, static (x, next) => next(x) + 1)
        );

        using var owner2Scope = new TeardownScope();
        IPipelineRegistry owner2 = registry.CreateScoped(
            2,
            "org.owner",
            "m2",
            owner2Scope,
            static () => true
        );
        IPipeline<int, int> replacement = owner2.Define(key, static x => x);

        Assert.Equal(
            PortStatus.Missing,
            staleView.Add(EventPriority.Normal, static (x, next) => next(x) + 1)
        );
        Assert.Equal(42, replacement.Invoke(42));

        Assert.Equal(
            PortStatus.Ready,
            consumer.For(key).Add(EventPriority.Normal, static (x, next) => next(x) + 1)
        );
        Assert.Equal(43, replacement.Invoke(42));
    }
}
