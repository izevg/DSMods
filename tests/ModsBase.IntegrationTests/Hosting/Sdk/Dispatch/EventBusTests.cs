using System;
using System.Collections.Generic;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk.Dispatch;

public sealed class EventBusTests
{
    private readonly record struct TestCancel(NamespacedId Operation) : ICancellableEvent;

    private readonly record struct TestFact(int Code);

    private readonly record struct OwnedSignal(int Sequence);

    private readonly record struct Hop1(int Value);

    private readonly record struct Hop2(int Value);

    private readonly record struct Hop3(int Value);

    private readonly record struct Hop4(int Value);

    private readonly record struct Hop5(int Value);

    private readonly record struct Hop6(int Value);

    private readonly record struct Hop7(int Value);

    private readonly record struct Hop8(int Value);

    private readonly record struct Hop9(int Value);

    [Fact]
    public void OrderingFirstVetoMonitorAndFaultIsolationBehaveDeterministically()
    {
        using var log = new ManualLogSource("eventbus-tests");
        using var scope = new TeardownScope();
        var bus = new EventBus(log);
        var testAsm = typeof(EventBusTests).Assembly;
        IEventBus modA = bus.CreateScoped(0, "org.alpha", "m1", scope, static () => true, testAsm);
        IEventBus modB = bus.CreateScoped(0, "org.beta", "m1", scope, static () => true, testAsm);

        var trace = new List<string>();
        var reason = new NamespacedId("org.alpha", "blocked");
        int faultingCalls = 0;

        modB.Subscribe<TestCancel>(
            EventPriority.Normal,
            (in TestCancel _, in EventOutcome _) =>
            {
                trace.Add("beta-normal");
                return default;
            }
        );
        modA.Subscribe<TestCancel>(
            EventPriority.Highest,
            (in TestCancel _, in EventOutcome _) =>
            {
                faultingCalls++;
                throw new InvalidOperationException("bad listener");
            }
        );
        modA.Subscribe<TestCancel>(
            EventPriority.Normal,
            (in TestCancel _, in EventOutcome _) =>
            {
                trace.Add("alpha-normal-veto");
                return new EventDecision(true, reason);
            }
        );
        modB.Subscribe<TestCancel>(
            EventPriority.Monitor,
            (in TestCancel _, in EventOutcome current) =>
            {
                trace.Add(current.Cancelled ? "monitor-saw-cancel" : "monitor-saw-pass");
                return new EventDecision(false, null);
            }
        );

        EventOutcome first = modA.Publish(new TestCancel(new NamespacedId("org.alpha", "op")));
        EventOutcome second = modA.Publish(new TestCancel(new NamespacedId("org.alpha", "op")));

        Assert.True(first.Cancelled);
        Assert.Equal("org.alpha", first.Owner);
        Assert.Equal(reason, first.Reason);
        Assert.Equal(1, faultingCalls);
        Assert.True(second.Cancelled);
        Assert.Equal(
            ["alpha-normal-veto", "monitor-saw-cancel", "alpha-normal-veto", "monitor-saw-cancel"],
            trace
        );
    }

    [Fact]
    public void MonitorCannotCancelAndNonCancellableIgnoresCancel()
    {
        using var scope = new TeardownScope();
        var bus = new EventBus(null);
        IEventBus mod = bus.CreateScoped(
            0,
            "org.alpha",
            "m1",
            scope,
            static () => true,
            typeof(EventBusTests).Assembly
        );

        mod.Subscribe<TestCancel>(
            EventPriority.Monitor,
            (in TestCancel _, in EventOutcome _) =>
                new EventDecision(true, new NamespacedId("org.alpha", "illegal"))
        );
        mod.Subscribe<TestFact>(
            EventPriority.Highest,
            (in TestFact _, in EventOutcome _) =>
                new EventDecision(true, new NamespacedId("org.alpha", "ignored"))
        );

        EventOutcome cancelOutcome = mod.Publish(
            new TestCancel(new NamespacedId("org.alpha", "op"))
        );
        EventOutcome factOutcome = mod.Publish(new TestFact(42));

        Assert.False(cancelOutcome.Cancelled);
        Assert.False(factOutcome.Cancelled);
    }

    [Fact]
    public void UnsubscribeDuringDispatchAndDepthGuardAreEnforced()
    {
        using var scope = new TeardownScope();
        var bus = new EventBus(null);
        IEventBus mod = bus.CreateScoped(
            0,
            "org.alpha",
            "m1",
            scope,
            static () => true,
            typeof(EventBusTests).Assembly
        );

        int calls = 0;
        EventSubscription? sub = null;
        sub = mod.Subscribe<TestFact>(
            EventPriority.Normal,
            (in TestFact _, in EventOutcome _) =>
            {
                calls++;
                sub?.Dispose();
                return default;
            }
        );

        mod.Publish(new TestFact(1));
        mod.Publish(new TestFact(2));
        Assert.Equal(1, calls);

        mod.Subscribe<TestFact>(
            EventPriority.Normal,
            (in TestFact v, in EventOutcome _) =>
            {
                mod.Publish(new TestFact(v.Code + 1));
                return default;
            }
        );

        EventOutcome reentrant = mod.Publish(new TestFact(0));
        Assert.False(reentrant.Cancelled);
    }

    [Fact]
    public void ForeignPublishSystemPublishCancellableReentryAndCrossTypeDepthAreRejected()
    {
        using var scope = new TeardownScope();
        var bus = new EventBus(null);
        var testAsm = typeof(EventBusTests).Assembly;
        IEventBus modA = bus.CreateScoped(0, "org.alpha", "m1", scope, static () => true, testAsm);
        IEventBus modB = bus.CreateScoped(0, "org.beta", "m1", scope, static () => true, testAsm);
        IEventBus unbound = bus.CreateScoped(
            0,
            "org.unbound",
            "m1",
            scope,
            static () => true,
            ownerAssembly: null
        );
        IEventBus foreignAsm = bus.CreateScoped(
            0,
            "org.gamma",
            "m1",
            scope,
            static () => true,
            ownerAssembly: typeof(EventBus).Assembly
        );

        // 1. Unbound and foreign publishers are rejected before claiming ownership.
        int observed = 0;
        modB.Subscribe<OwnedSignal>(
            EventPriority.Normal,
            (in OwnedSignal _, in EventOutcome _) =>
            {
                observed++;
                return default;
            }
        );
        Assert.Throws<InvalidOperationException>(() => unbound.Publish(new OwnedSignal(0)));
        Assert.Throws<InvalidOperationException>(() => foreignAsm.Publish(new OwnedSignal(0)));
        modA.Publish(new OwnedSignal(1));
        Assert.Equal(1, observed);
        Assert.Throws<InvalidOperationException>(() => modB.Publish(new OwnedSignal(2)));
        Assert.Equal(1, observed);

        // 2. System payload (ModsBase.Domain) cannot be published by mods, only by host endpoint.
        int intentCount = 0;
        modA.Subscribe<Intent>(
            EventPriority.Normal,
            (in Intent _, in EventOutcome _) =>
            {
                intentCount++;
                return default;
            }
        );
        var intent = new Intent(new NamespacedId("modsbase", "op"), default, default);
        Assert.Throws<InvalidOperationException>(() => modA.Publish(in intent));
        Assert.Equal(0, intentCount);
        bus.PublishHost(in intent);
        Assert.Equal(1, intentCount);

        // 3. Re-entry into the same cancellable channel is rejected before dispatch.
        VerifyCancellableReentryRejected(modA);

        // 4. Cross-type nesting depth > 8 is rejected cleanly at depth 9.
        VerifyCrossTypeNestingDepthCap(modA);
    }

    private static void VerifyCancellableReentryRejected(IEventBus mod)
    {
        int cancelHits = 0;
        InvalidOperationException? reentryError = null;
        mod.Subscribe<TestCancel>(
            EventPriority.Normal,
            (in TestCancel value, in EventOutcome _) =>
            {
                cancelHits++;
                try
                {
                    mod.Publish(in value);
                }
                catch (InvalidOperationException error)
                {
                    reentryError = error;
                }

                return default;
            }
        );
        mod.Publish(new TestCancel(new NamespacedId("org.alpha", "mutate")));
        Assert.NotNull(reentryError);
        Assert.Equal(1, cancelHits);
    }

    private static void VerifyCrossTypeNestingDepthCap(IEventBus mod)
    {
        int reached = 0;
        int hop9Calls = 0;
        InvalidOperationException? depthError = null;

        ChainHop<Hop1, Hop2>(mod, () => reached++, new Hop2(2));
        ChainHop<Hop2, Hop3>(mod, () => reached++, new Hop3(3));
        ChainHop<Hop3, Hop4>(mod, () => reached++, new Hop4(4));
        ChainHop<Hop4, Hop5>(mod, () => reached++, new Hop5(5));
        ChainHop<Hop5, Hop6>(mod, () => reached++, new Hop6(6));
        ChainHop<Hop6, Hop7>(mod, () => reached++, new Hop7(7));
        ChainHop<Hop7, Hop8>(mod, () => reached++, new Hop8(8));
        mod.Subscribe<Hop8>(
            EventPriority.Normal,
            (in Hop8 v, in EventOutcome _) =>
            {
                reached++;
                try
                {
                    mod.Publish(new Hop9(v.Value + 1));
                }
                catch (InvalidOperationException error)
                {
                    depthError = error;
                }

                return default;
            }
        );
        mod.Subscribe<Hop9>(
            EventPriority.Normal,
            (in Hop9 _, in EventOutcome _) =>
            {
                hop9Calls++;
                return default;
            }
        );

        mod.Publish(new Hop1(1));
        Assert.Equal(8, reached);
        Assert.Equal(0, hop9Calls);
        Assert.NotNull(depthError);
    }

    [Fact]
    public void ScopeDisposalAndListenerFaultImmediatelyDeactivatePublicEventSubscription()
    {
        var bus = new EventBus(null);
        var testAsm = typeof(EventBusTests).Assembly;
        var scope = new TeardownScope();
        IEventBus mod = bus.CreateScoped(0, "org.alpha", "m1", scope, static () => true, testAsm);

        EventSubscription scopedSub = mod.Subscribe<TestFact>(
            EventPriority.Normal,
            static (in TestFact _, in EventOutcome _) => default
        );
        EventSubscription faultingSub = mod.Subscribe<TestFact>(
            EventPriority.Highest,
            static (in TestFact _, in EventOutcome _) =>
                throw new InvalidOperationException("listener fault")
        );

        Assert.True(scopedSub.IsActive);
        Assert.True(faultingSub.IsActive);

        mod.Publish(new TestFact(1));
        Assert.False(faultingSub.IsActive);
        Assert.True(scopedSub.IsActive);

        scope.Dispose();
        Assert.False(scopedSub.IsActive);
    }

    private static void ChainHop<TFrom, TTo>(IEventBus mod, Action onHit, TTo next)
        where TFrom : struct
        where TTo : struct
    {
        mod.Subscribe<TFrom>(
            EventPriority.Normal,
            (in TFrom _, in EventOutcome _) =>
            {
                onHit();
                mod.Publish(in next);
                return default;
            }
        );
    }
}
