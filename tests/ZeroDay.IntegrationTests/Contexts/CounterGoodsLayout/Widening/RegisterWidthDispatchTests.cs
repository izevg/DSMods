using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RegisterWidthDispatchTests
{
    private const string Owner = "com.dojinshishop.zeroday.countergoodslayout";
    private const string Foreign = "tests.register-layout.foreign";

    [Fact]
    public void ShippingLayoutWidensOnlyTheBodyAndRestoresItsChangesOnExactOwnerUnload()
    {
        using var scene = new CounterRuntimeHarness();
        using var folder = new TemporaryDirectory();
        var config = new ConfigFile(Path.Combine(folder.Path, "counter.cfg"), false);
        ConfigEntry<bool>? saved = RegisterCounterWidth.Enabled;
        RegisterCounterWidth.Enabled = config.Bind(
            "CounterGoodsLayout",
            "WidenRegisterCounter",
            true
        );
        try
        {
            var (unit, body, pos, mat) = CounterPrefab(scene);
            var registerLayout = new RegisterLayout();
            MethodInfo target = AccessTools.DeclaredMethod(
                typeof(RegisterLayout),
                nameof(RegisterLayout.Apply)
            );
            using var compiled = new ManagedPatchCompilation(target);
            using var foreign = new ExactPatchScope(Foreign);
            foreign.Patch(
                target,
                transpiler: new HarmonyMethod(
                    typeof(CounterRuntimeHarness),
                    nameof(CounterRuntimeHarness.ReplaceUnityCalls)
                )
            );
            using PatchLease lease = InstallWithEngineStubs(target);
            var run = compiled.GetWrapper<Action<RegisterLayout, Transform, Station>>();
            run(registerLayout, unit, mat);
            run(registerLayout, unit, mat);

            Assert.Equal(new Vector3(1.22f, 1f, 1f), scene.LocalScale(body));
            Assert.Equal(Vector3.one, scene.LocalScale(pos));
            Assert.Equal(0.12f, CounterRuntimeHarness.StubGetPosition(pos).x, precision: 4);
            Assert.Contains(Owner, Harmony.GetPatchInfo(target).Owners);

            lease.Dispose();

            Assert.Equal(Vector3.one, scene.LocalScale(body));
            Assert.Equal(Vector3.zero, CounterRuntimeHarness.StubGetPosition(pos));
            Assert.Equal(new[] { Foreign }, Harmony.GetPatchInfo(target).Owners);
        }
        finally
        {
            RegisterCounterWidth.Enabled = saved;
        }
    }

    private static PatchLease InstallWithEngineStubs(MethodInfo target)
    {
        var plan = new PatchPlan();
        plan.Patch(
            target,
            new HarmonyMethod(typeof(RegisterWidthDispatchTests), nameof(BeforeApply)),
            new HarmonyMethod(typeof(RegisterWidthDispatchTests), nameof(AfterApply))
        );
        return PatchInstaller.Install(
            Owner,
            plan,
            scope =>
                scope.Register(
                    CounterRuntimeHarness.GetCompiled<Action>(
                        typeof(RegisterCounterWidth),
                        nameof(RegisterCounterWidth.RestoreAll),
                        []
                    )
                )
        );
    }

    private static void BeforeApply(Transform unit) =>
        CounterRuntimeHarness.GetCompiled<Action<Transform>>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.BeforeApply),
            [typeof(Transform)]
        )(unit);

    private static void AfterApply(Transform unit, Station mat, bool __runOriginal) =>
        CounterRuntimeHarness.GetCompiled<Action<Transform, Station, bool>>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.AfterApply),
            [typeof(Transform), typeof(Station), typeof(bool)]
        )(unit, mat, __runOriginal);

    private static (Transform, Transform, Transform, Station) CounterPrefab(
        CounterRuntimeHarness scene
    )
    {
        Transform unit = scene.CreateGameObject().Transform;
        Transform body = scene.CreateGameObject().Transform;
        Transform pos = scene.CreateGameObject().Transform;
        scene.SetName(body, "FX_RegisterCounter_Body");
        scene.SetName(pos, "FX_RegisterCounter_POS");
        scene.SetParent(body, unit);
        scene.SetParent(pos, unit);
        Station mat = scene.AddComponent<Station>(scene.CreateGameObject().Go);
        return (unit, body, pos, mat);
    }
}
