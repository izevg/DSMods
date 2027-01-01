using System;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class BoundsDispatchTests
{
    private static int s_calls;

    [Fact]
    public void GoodAtConsumesThePatchedBoundsOfResultBeforeAnyInactiveFallback()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject();
        CounterItem item = scene.AddComponent<CounterItem>(go);
        scene.AddRenderer(
            go,
            FakeUnityObject.CreateLive<MeshRenderer>(),
            new Bounds(Vector3.zero, Vector3.one),
            enabled: false,
            active: false
        );
        var target = AccessTools.DeclaredMethod(
            typeof(RegisterMode),
            nameof(RegisterMode.BoundsOf)
        );
        using var compilation = new ManagedPatchCompilation(target);
        using var foreign = new ExactPatchScope("test.customitems.bounds");
        foreign.Patch(
            target,
            prefix: new HarmonyMethod(typeof(BoundsDispatchTests), nameof(ForeignBounds))
        );
        scene.RegisterBoundsOverride = compilation.GetWrapper<Func<GameObject, Bounds?>>();
        var goodAt = CounterRuntimeHarness.GetCompiled<Func<CounterItem, Bounds>>(
            typeof(RegisterHotPathPatch),
            "GoodBounds",
            [typeof(CounterItem)]
        );
        s_calls = 0;

        Bounds actual = goodAt(item);

        Assert.Equal(new Bounds(Vector3.right * 6f, Vector3.one), actual);
        Assert.Equal(1, s_calls);
    }

    private static bool ForeignBounds(ref Bounds? __result)
    {
        s_calls++;
        __result = new Bounds(Vector3.right * 6f, Vector3.one);
        return false;
    }
}
