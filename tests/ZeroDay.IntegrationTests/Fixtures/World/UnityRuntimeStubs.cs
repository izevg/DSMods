using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Depth;
using Unity.Profiling;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class UnityRuntimeStubs
{
    private static ShopGame? s_shopInstance;
    private static DepthGame? s_depthInstance;

    internal static Harmony Install()
    {
        ManagedPatchCompilation.RegisterResolver();
        var harmony = new Harmony("dojinshi.tests.unity-stubs");
        harmony.Patch(
            AccessTools.DeclaredConstructor(typeof(ProfilerMarker), [typeof(string)]),
            transpiler: new HarmonyMethod(typeof(UnityRuntimeStubs), nameof(StubProfilerMarker))
        );
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(ShopGame), nameof(ShopGame.Instance)),
            prefix: new HarmonyMethod(typeof(UnityRuntimeStubs), nameof(GetShopInstance))
        );
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(DepthGame), nameof(DepthGame.Instance)),
            prefix: new HarmonyMethod(typeof(UnityRuntimeStubs), nameof(GetDepthInstance))
        );
        harmony.Patch(
            AccessTools.PropertyGetter(typeof(DepthFixture), nameof(DepthFixture.Level)),
            prefix: new HarmonyMethod(typeof(UnityRuntimeStubs), nameof(GetFixtureLevel))
        );
        VisualElementFixture.Install(harmony);
        return harmony;
    }

    internal static IDisposable UseShopInstance(ShopGame? shop)
    {
        ShopGame? previous = s_shopInstance;
        s_shopInstance = shop;
        return new ActionScope(() => s_shopInstance = previous);
    }

    internal static IDisposable UseDepthInstance(DepthGame? depth)
    {
        DepthGame? previous = s_depthInstance;
        s_depthInstance = depth;
        return new ActionScope(() => s_depthInstance = previous);
    }

    private static bool GetShopInstance(ref ShopGame? __result)
    {
        __result = s_shopInstance;
        return false;
    }

    private static bool GetDepthInstance(ref DepthGame? __result)
    {
        __result = s_depthInstance;
        return false;
    }

    private static bool GetFixtureLevel(DepthFixture __instance, ref string __result)
    {
        __result = string.IsNullOrEmpty(__instance.record?.level) ? "1F" : __instance.record.level;
        return false;
    }

    private static IEnumerable<CodeInstruction> StubProfilerMarker() =>
        [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Initobj, typeof(ProfilerMarker)),
            new CodeInstruction(OpCodes.Ret),
        ];

    private sealed class ActionScope(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

[CollectionDefinition("StaticGameState", DisableParallelization = true)]
public sealed class StaticGameStateSuite : ICollectionFixture<UnityRuntimeFixture>;

public sealed class UnityRuntimeFixture : IDisposable
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Usage",
        "CA2213",
        Justification = "Harmony.Dispose removes owner-wide patches; the fixture removes its exact owner per original."
    )]
    private readonly Harmony _scope = UnityRuntimeStubs.Install();

    public void Dispose()
    {
        foreach (var original in System.Linq.Enumerable.ToArray(_scope.GetPatchedMethods()))
        {
            _scope.Unpatch(original, HarmonyPatchType.All, _scope.Id);
        }
    }
}
