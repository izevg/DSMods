using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.Runtime.UI;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources;

public sealed class ScopeAndScreenTests
{
    [Fact]
    public void TeardownRunsEveryCallbackInReverseOrderOnceEvenWhenOneThrows()
    {
        using var scope = new TeardownScope();
        var order = new List<int>();
        scope.Register(() => order.Add(1));
        scope.Register(static () => throw new InvalidOperationException("callback failed"));
        scope.Register(() => order.Add(3));

        var error = Assert.Throws<AggregateException>(scope.Dispose);
        scope.Dispose();

        Assert.IsType<InvalidOperationException>(Assert.Single(error.InnerExceptions));
        Assert.Equal([3, 1], order);
    }

    [Fact]
    public void SettingRebasesToAThirdPartyChangeBeforeRestoring()
    {
        using var scope = new TeardownScope();
        int value = 3;
        var owner = new object();
        var setting = new ScopedSetting<int>(() => value, next => value = next);
        setting.Apply(scope, owner, 1, 5);
        value = 8;
        setting.Apply(scope, owner, 1, 9);

        scope.Dispose();

        Assert.Equal(8, value);
    }

    [Fact]
    public void ScreenRegistrationRejectsADuplicateLiveKey()
    {
        using var screens = new ScreenRegistry();
        var first = new object();
        using IDisposable subscription = screens.Register(first, "mod", "screen", 1, _ => { });

        var error = Record.Exception(() =>
            screens.Register(new object(), "MOD", "screen", 1, _ => { })
        );

        Assert.IsType<InvalidOperationException>(error);
        GC.KeepAlive(first);
    }

    [Fact]
    public void DestroyedScreenOwnerStopsItsSubscriptionAndReleasesTheKey()
    {
        using var screens = new ScreenRegistry();
        GameObject owner = FakeUnityObject.CreateLive<GameObject>();
        int releases = 0;
        using IDisposable subscription = screens.Register(
            owner,
            "mod",
            "screen",
            1,
            scope => scope.Register(() => releases++)
        );
        FakeUnityObject.MarkDestroyed(owner);

        using IDisposable next = screens.Register(new object(), "mod", "screen", 1, _ => { });

        Assert.Equal(1, releases);
    }
}
