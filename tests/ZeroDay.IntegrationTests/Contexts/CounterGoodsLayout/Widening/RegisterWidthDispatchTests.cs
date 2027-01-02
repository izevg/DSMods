using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using UnityEngine.SceneManagement;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RegisterWidthDispatchTests
{
    private const string Owner = "com.dojinshishop.zeroday.countergoodslayout";
    private const string Foreign = "tests.register-layout.foreign";

    private static readonly string[] RightDirectChildren =
    [
        "FX_RegisterCounter_Rack.001",
        "FX_RegisterCounter_RackNotes",
        "FX_RegisterCounter_slot_Peg124_0545",
        "FX_RegisterCounter_slot_Peg124_0640",
        "FX_RegisterCounter_slot_Peg124_0735",
        "FX_RegisterCounter_slot_Peg144_0545",
        "FX_RegisterCounter_slot_Peg144_0640",
        "FX_RegisterCounter_slot_Peg144_0735",
        "FX_RegisterCounter_Printer.001",
        "FX_RegisterCounter_receipt_printer",
        "cab_prn0",
        "cab_prn1",
    ];

    private static readonly string[] LeftDirectChildren =
    [
        "FX_RegisterCounter_Monitor.001",
        "FX_RegisterCounter_PC_Screen",
        "FX_RegisterCounter_shop_pc",
        "FX_RegisterCounter_Keyboard.001",
        "FX_RegisterCounter_Keycaps",
        "FX_RegisterCounter_Mouse.001",
        "cab_kb",
        "cab_mon0",
        "cab_mon1",
        "cab_mouse",
        "tape_mon",
        "FX_RegisterCounter_POS.001",
        "FX_RegisterCounter_POS_Screen",
        "FX_RegisterCounter_POS_VFD",
        "FX_RegisterCounter_pos_screen",
        "FX_RegisterCounter_Scanner",
        "FX_RegisterCounter_ScannerStand",
        "FX_RegisterCounter_register_scanner",
        "cab_pos0",
        "cab_pos1",
        "cab_scan_a",
        "cab_scan_b",
        "cab_scan_coil",
        "cab_scan_plug",
        "FX_RegisterCounter_CardTerminal.001",
        "FX_RegisterCounter_Card_Screen",
        "FX_RegisterCounter_card_terminal",
        "cab_card",
        "FX_RegisterCounter_CounterMat.001",
    ];

    private static readonly string[] UnmovedDirectChildren =
    [
        "FX_RegisterCounter_Front",
        "FX_RegisterCounter_Under.001",
        "FX_RegisterCounter_CashDrawer",
        "FX_RegisterCounter_cash_drawer",
        "FX_RegisterCounter_CashTray.001",
        "FX_RegisterCounter_cash_tray",
        "FX_RegisterCounter_clerk_stand",
        "FX_RegisterCounter_bag_dispenser",
        "FX_RegisterCounter_SneezeGuard",
    ];

    [Fact]
    public void ShippingLayoutSlicesTabletopWithoutScalingBodyShiftsAllPeripheralsAndRestoresOnUnload()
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
            CounterRig rig = BuildShippingCounterRig(scene);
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
            var layout = new RegisterLayout();

            run(layout, rig.Unit, rig.Mat);
            Mesh widenedFirst = Assert.IsType<Mesh>(scene.GetFilterMesh(rig.BodyFilter));
            Assert.NotSame(rig.OriginalMesh, widenedFirst);
            Assert.Same(widenedFirst, scene.GetColliderMesh(rig.BodyCollider));
            Assert.Equal(6, scene.DirtyShelfSlots.Count);
            Assert.Equal(6, scene.DirtyShelfSlots.Distinct().Count());

            // Second Apply must produce zero drift, reuse the cached widened mesh,
            // and keep total rack-slot Dirty calls at 6 (not 12).
            run(layout, rig.Unit, rig.Mat);
            Assert.Same(widenedFirst, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Empty(scene.RetiredResources);
            Assert.Equal(6, scene.DirtyShelfSlots.Count);
            AssertWidenedLayoutState(scene, rig, widenedFirst);
            Assert.Contains(Owner, Harmony.GetPatchInfo(target).Owners);

            lease.Dispose();

            AssertRestoredLayoutState(scene, rig, widenedFirst);
            Assert.Equal(new[] { Foreign }, Harmony.GetPatchInfo(target).Owners);
        }
        finally
        {
            RegisterCounterWidth.Enabled = saved;
        }
    }

    private static void AssertWidenedLayoutState(
        CounterRuntimeHarness scene,
        CounterRig rig,
        Mesh widened
    )
    {
        Assert.Equal(Vector3.one, scene.LocalScale(rig.Body));
        Assert.Equal(2.0008f, scene.GetMeshData(widened).Bounds.size.x, precision: 4);
        Assert.Equal(1.6400f, scene.GetMeshData(rig.OriginalMesh).Bounds.size.x, precision: 4);
        foreach (string name in RightDirectChildren)
        {
            Assert.Equal(
                -0.160f,
                CounterRuntimeHarness.StubGetPosition(rig.Parts[name]).x,
                precision: 4
            );
        }

        foreach (string name in LeftDirectChildren)
        {
            Assert.Equal(
                0.145f,
                CounterRuntimeHarness.StubGetPosition(rig.Parts[name]).x,
                precision: 4
            );
        }

        foreach (string name in UnmovedDirectChildren)
        {
            Assert.Equal(Vector3.zero, CounterRuntimeHarness.StubGetPosition(rig.Parts[name]));
        }

        Assert.Equal(
            -RegisterTabletopProfile.BagStandShiftMeters,
            CounterRuntimeHarness.StubGetPosition(rig.Parts["RegisterBagStand"]).x,
            precision: 4
        );

        Assert.Equal(
            new Vector3(0.225f, 0.9535f, -0.195f),
            CounterRuntimeHarness.StubGetPosition(rig.MatTransform)
        );
    }

    private static void AssertRestoredLayoutState(
        CounterRuntimeHarness scene,
        CounterRig rig,
        Mesh widened
    )
    {
        Assert.Equal(Vector3.one, scene.LocalScale(rig.Body));
        Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
        Assert.Same(rig.OriginalMesh, scene.GetColliderMesh(rig.BodyCollider));
        Assert.Contains(widened, scene.RetiredResources);
        foreach (Transform part in rig.Parts.Values)
        {
            Assert.Equal(Vector3.zero, CounterRuntimeHarness.StubGetPosition(part));
        }
    }

    [Fact]
    public void DisablingConfigAndReapplyingRestoresOriginalMeshAndRetiresRuntimeCopy()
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
            CounterRig rig = BuildShippingCounterRig(scene);
            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);
            Mesh widened = Assert.IsType<Mesh>(scene.GetFilterMesh(rig.BodyFilter));

            RegisterCounterWidth.Enabled.Value = false;
            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Same(rig.OriginalMesh, scene.GetColliderMesh(rig.BodyCollider));
            Assert.Contains(widened, scene.RetiredResources);
            Assert.Equal(
                Vector3.zero,
                CounterRuntimeHarness.StubGetPosition(rig.Parts["FX_RegisterCounter_POS.001"])
            );
            Assert.Equal(
                Vector3.zero,
                CounterRuntimeHarness.StubGetPosition(rig.Parts["RegisterBagStand"])
            );
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void LazilyCreatedRegisterBagStandShiftsOnceIdempotentlyClampsToEdgeAndRestores()
    {
        using var scene = new CounterRuntimeHarness();
        using var folder = new TemporaryDirectory();
        var config = new ConfigFile(Path.Combine(folder.Path, "counter-bag.cfg"), false);
        ConfigEntry<bool>? saved = RegisterCounterWidth.Enabled;
        RegisterCounterWidth.Enabled = config.Bind(
            "CounterGoodsLayout",
            "WidenRegisterCounter",
            true
        );
        try
        {
            CounterRig rig = BuildShippingCounterRig(scene);
            // Detach pre-built RegisterBagStand so Apply runs before BagStack creates it.
            Transform prebuiltStand = rig.Parts["RegisterBagStand"];
            scene.SetParent(prebuiltStand, null);

            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            // Create RegisterBagStand lazily after Apply at shipping bounds [+0.6208, +0.8185] (in -X = [-0.8185, -0.6208]).
            (GameObject standGo, Transform stand) = scene.CreateGameObject(
                new Vector3(-0.72f, 0.9535f, 0.23f)
            );
            scene.SetName(stand, "RegisterBagStand");
            scene.SetParent(stand, rig.Unit);
            scene.AddRenderer(
                standGo,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(Vector3.zero, new Vector3(0.1977f, 0.0567f, 0.1427f)),
                enabled: true,
                active: true
            );

            var ensure = CounterRuntimeHarness.GetCompiled<Action<Transform?>>(
                typeof(RegisterCounterWidth),
                nameof(RegisterCounterWidth.EnsureBagStandShifted),
                [typeof(Transform)]
            );
            ensure(rig.Unit);
            Vector3 shifted = CounterRuntimeHarness.StubGetPosition(stand);
            Assert.Equal(-0.72f - RegisterTabletopProfile.BagStandShiftMeters, shifted.x, 4);

            // Repeated EnsureBagStandShifted must be idempotent (zero double-shift).
            ensure(rig.Unit);
            Assert.Equal(shifted, CounterRuntimeHarness.StubGetPosition(stand));

            // Restoring returns lazily shifted RegisterBagStand to its exact original position.
            InvokeRestoreAll();
            Assert.Equal(-0.72f, CounterRuntimeHarness.StubGetPosition(stand).x, 4);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void ShortRegisterSmallCounterIsSkippedWithoutModifyingMeshOrPeripherals()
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
            CounterRig rig = BuildShippingCounterRig(scene, unitName: "FX_RegisterSmall");
            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Equal(
                Vector3.zero,
                CounterRuntimeHarness.StubGetPosition(rig.Parts["FX_RegisterCounter_POS.001"])
            );
            Assert.Empty(scene.DirtyShelfSlots);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void SecondTillWidensAndUnloadsIndependentlyWhileSharingCachedMesh()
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
            Mesh sharedSource = CreateShippingBodyMesh(scene);
            CounterRig mainTill = BuildShippingCounterRig(
                scene,
                sharedMesh: sharedSource,
                sceneHandle: 10
            );
            CounterRig secondTill = BuildShippingCounterRig(
                scene,
                sharedMesh: sharedSource,
                sceneHandle: 20
            );

            InvokeAfterApply(mainTill.Unit, mainTill.Mat, __runOriginal: true);
            InvokeAfterApply(secondTill.Unit, secondTill.Mat, __runOriginal: true);

            Mesh widenedMain = Assert.IsType<Mesh>(scene.GetFilterMesh(mainTill.BodyFilter));
            Mesh widenedSecond = Assert.IsType<Mesh>(scene.GetFilterMesh(secondTill.BodyFilter));
            Assert.Same(widenedMain, widenedSecond);

            InvokeOnSceneUnloaded(CounterRuntimeHarness.CreateSceneHandle(20));

            Assert.Same(sharedSource, scene.GetFilterMesh(secondTill.BodyFilter));
            Assert.Same(widenedMain, scene.GetFilterMesh(mainTill.BodyFilter));
            Assert.Empty(scene.RetiredResources);

            InvokeOnSceneUnloaded(CounterRuntimeHarness.CreateSceneHandle(10));

            Assert.Same(sharedSource, scene.GetFilterMesh(mainTill.BodyFilter));
            Assert.Contains(widenedMain, scene.RetiredResources);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void ClearanceGuardAbortsWideningWhenPeripheralViolatesThirtyMillimeterEdgeMargin()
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
            CounterRig rig = BuildShippingCounterRig(scene);
            GameObject printerGo = UnitySceneFixture.StubComponentGetGameObject(
                rig.Parts["FX_RegisterCounter_Printer.001"]
            );
            // Place printer so shifting by +0.160 m along Register.Right leaves only 10 mm margin (< 30 mm).
            scene.AddRenderer(
                printerGo,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(new Vector3(-0.77f, 0.98f, 0f), new Vector3(0.12f, 0.12f, 0.12f)),
                enabled: true,
                active: true
            );

            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Equal(
                Vector3.zero,
                CounterRuntimeHarness.StubGetPosition(rig.Parts["FX_RegisterCounter_Printer.001"])
            );
            Assert.Single(scene.RetiredResources);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void ClearanceGuardAbortsWideningWhenShiftCreatesNewCrossGroupOverlap()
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
            CounterRig rig = BuildShippingCounterRig(scene);
            GameObject scannerGo = UnitySceneFixture.StubComponentGetGameObject(
                rig.Parts["FX_RegisterCounter_ScannerStand"]
            );
            GameObject guardGo = UnitySceneFixture.StubComponentGetGameObject(
                rig.Parts["FX_RegisterCounter_SneezeGuard"]
            );
            // Disjoint before shift (-0.10 vs +0.05 in local X), overlapping after +0.145 shift!
            scene.AddRenderer(
                scannerGo,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(new Vector3(-0.10f, 0.98f, 0f), new Vector3(0.08f, 0.12f, 0.12f)),
                enabled: true,
                active: true
            );
            scene.AddRenderer(
                guardGo,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(new Vector3(0.05f, 0.98f, 0f), new Vector3(0.08f, 0.12f, 0.12f)),
                enabled: true,
                active: true
            );

            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Equal(
                Vector3.zero,
                CounterRuntimeHarness.StubGetPosition(rig.Parts["FX_RegisterCounter_ScannerStand"])
            );
            Assert.Single(scene.RetiredResources);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void ExceptionInsideValidateClearanceAfterRestoreAllRetiresStagedMeshWithoutLeaking()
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
            InvokeRestoreAll();
            CounterRig rig = BuildShippingCounterRig(scene);
            GameObject printerGo = UnitySceneFixture.StubComponentGetGameObject(
                rig.Parts["FX_RegisterCounter_Printer.001"]
            );
            scene.AddRenderer(
                printerGo,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                new Bounds(new Vector3(-0.72f, 0.98f, 0f), new Vector3(0.12f, 0.12f, 0.12f)),
                enabled: true,
                active: true
            );
            scene.OnReadRendererBounds = () =>
                throw new InvalidOperationException("Simulated ValidateClearance failure");

            Assert.Throws<InvalidOperationException>(() =>
                InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true)
            );

            Assert.Same(rig.OriginalMesh, scene.GetFilterMesh(rig.BodyFilter));
            Assert.Same(rig.OriginalMesh, scene.GetColliderMesh(rig.BodyCollider));
            Assert.Single(scene.RetiredResources);
            Assert.Equal(0, CachedWidenedMeshCount());
        }
        finally
        {
            scene.OnReadRendererBounds = null;
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void RepeatedApplyCoalescesRackSlotDirtyNotificationsToOncePerMovedSlot()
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
            CounterRig rig = BuildShippingCounterRig(scene);
            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);
            InvokeBeforeApply(rig.Unit);
            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);

            Assert.Equal(6, scene.DirtyShelfSlots.Count);
            Assert.Equal(6, scene.DirtyShelfSlots.Distinct().Count());

            InvokeRestoreAll();
            Assert.Equal(12, scene.DirtyShelfSlots.Count);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    private static int CachedWidenedMeshCount()
    {
        FieldInfo cacheField = typeof(RegisterCounterMeshAdapter).GetField(
            "Cache",
            BindingFlags.Static | BindingFlags.NonPublic
        )!;
        var cache = (System.Collections.IDictionary)cacheField.GetValue(null)!;
        return cache.Count;
    }

    [Fact]
    public void ApplyingAndRestoringWideningInvalidatesCounterSceneReaderSurfaceCache()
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
            CounterRig rig = BuildShippingCounterRig(scene, yUpTabletop: true);
            scene.RegisterOrigin = new Vector3(0f, 0.95f, 0f);
            scene.RegisterRight = new Vector3(-1f, 0f, 0f);
            scene.RegisterToClerk = new Vector3(0f, 0f, 1f);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
            register.mat = rig.Mat;
            var measure = CounterRuntimeHarness.GetCompiled<
                Func<Register, Transform, CounterSurface?>
            >(typeof(CounterSceneReader), "MeasureUnit", [typeof(Register), typeof(Transform)]);

            CounterSurface before = Assert.IsType<CounterSurface>(measure(register, rig.Unit));
            Assert.Equal(-0.808f, before.SupportBounds.MinX, precision: 3);
            Assert.Equal(0.808f, before.SupportBounds.MaxX, precision: 3);

            InvokeAfterApply(rig.Unit, rig.Mat, __runOriginal: true);
            CounterSurface widened = Assert.IsType<CounterSurface>(measure(register, rig.Unit));
            Assert.NotSame(before, widened);
            Assert.Equal(-0.9884f, widened.SupportBounds.MinX, precision: 3);
            Assert.Equal(0.9884f, widened.SupportBounds.MaxX, precision: 3);

            InvokeRestoreAll();
            CounterSurface restored = Assert.IsType<CounterSurface>(measure(register, rig.Unit));
            Assert.NotSame(widened, restored);
            Assert.Equal(-0.808f, restored.SupportBounds.MinX, precision: 3);
            Assert.Equal(0.808f, restored.SupportBounds.MaxX, precision: 3);
        }
        finally
        {
            InvokeRestoreAll();
            RegisterCounterWidth.Enabled = saved;
        }
    }

    [Fact]
    public void CounterSceneReaderProjectsProtrudingRackSlotMerchandiseWithoutCheckoutItems()
    {
        using var scene = new CounterRuntimeHarness();
        CounterRig rig = BuildShippingCounterRig(scene, yUpTabletop: true);
        scene.RegisterOrigin = new Vector3(0f, 0.95f, 0f);
        scene.RegisterRight = new Vector3(-1f, 0f, 0f);
        scene.RegisterToClerk = new Vector3(0f, 0f, 1f);

        // Hang a stocked Product under one of the 6 rack peg slots.
        Transform pegSlot = rig.Parts["FX_RegisterCounter_slot_Peg124_0545"];
        (GameObject hangingGo, Transform hangingTransform) = scene.CreateGameObject(
            new Vector3(-0.72f, 1.05f, -0.05f)
        );
        scene.SetParent(hangingTransform, pegSlot);
        scene.AddComponent<Product>(hangingGo);
        scene.AddRenderer(
            hangingGo,
            FakeUnityObject.CreateLive<MeshRenderer>(),
            new Bounds(Vector3.zero, new Vector3(0.08f, 0.14f, 0.12f)),
            enabled: true,
            active: true
        );

        // Place a checkout CounterItem directly under unit — it must stay excluded.
        (GameObject basketGo, Transform basketTransform) = scene.CreateGameObject(
            new Vector3(-0.20f, 1.05f, 0.05f)
        );
        scene.SetParent(basketTransform, rig.Unit);
        scene.AddComponent<Product>(basketGo);
        scene.AddComponent<CounterItem>(basketGo);
        scene.AddRenderer(
            basketGo,
            FakeUnityObject.CreateLive<MeshRenderer>(),
            new Bounds(Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f)),
            enabled: true,
            active: true
        );

        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        register.mat = rig.Mat;
        var measure = CounterRuntimeHarness.GetCompiled<Func<Register, Transform, CounterSurface?>>(
            typeof(CounterSceneReader),
            "MeasureUnit",
            [typeof(Register), typeof(Transform)]
        );

        CounterSurface surface = Assert.IsType<CounterSurface>(measure(register, rig.Unit));
        CounterPropObstacle stockObstacle = Assert.Single(
            surface.Obstacles,
            static o =>
                string.Equals(
                    o.Name,
                    "RackStock/FX_RegisterCounter_slot_Peg124_0545",
                    StringComparison.Ordinal
                )
        );
        Assert.Equal(0.68f, stockObstacle.MinX, precision: 3);
        Assert.Equal(0.76f, stockObstacle.MaxX, precision: 3);
        Assert.DoesNotContain(surface.Obstacles, static o => o.MinX < 0.30f && o.MaxX > 0.10f);
    }

    private static PatchLease InstallWithEngineStubs(MethodInfo target)
    {
        var plan = new PatchPlan();
        plan.Patch(
            target,
            new HarmonyMethod(typeof(RegisterWidthDispatchTests), nameof(InvokeBeforeApply)),
            new HarmonyMethod(typeof(RegisterWidthDispatchTests), nameof(InvokeAfterApply))
        );
        return PatchInstaller.Install(Owner, plan, scope => scope.Register(InvokeRestoreAll));
    }

    private static void InvokeBeforeApply(Transform unit) =>
        CounterRuntimeHarness.GetCompiled<Action<Transform>>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.BeforeApply),
            [typeof(Transform)]
        )(unit);

    private static void InvokeAfterApply(Transform unit, Station mat, bool __runOriginal) =>
        CounterRuntimeHarness.GetCompiled<Action<Transform, Station, bool>>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.AfterApply),
            [typeof(Transform), typeof(Station), typeof(bool)]
        )(unit, mat, __runOriginal);

    private static void InvokeOnSceneUnloaded(Scene scene) =>
        CounterRuntimeHarness.GetCompiled<Action<Scene>>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.OnSceneUnloaded),
            [typeof(Scene)]
        )(scene);

    private static void InvokeRestoreAll() =>
        CounterRuntimeHarness.GetCompiled<Action>(
            typeof(RegisterCounterWidth),
            nameof(RegisterCounterWidth.RestoreAll),
            []
        )();

    private sealed record CounterRig(
        Transform Unit,
        Transform Body,
        MeshFilter BodyFilter,
        MeshCollider BodyCollider,
        Mesh OriginalMesh,
        Station Mat,
        Transform MatTransform,
        Dictionary<string, Transform> Parts
    );

    private static CounterRig BuildShippingCounterRig(
        CounterRuntimeHarness scene,
        string unitName = "FX_RegisterCounter",
        Mesh? sharedMesh = null,
        int sceneHandle = 1,
        bool yUpTabletop = false
    )
    {
        (GameObject unitGo, Transform unit) = scene.CreateGameObject();
        scene.SetName(unit, unitName);
        scene.SetScene(unitGo, sceneHandle);

        (GameObject bodyGo, Transform body) = scene.CreateGameObject();
        scene.SetName(body, "FX_RegisterCounter_Body");
        scene.SetParent(body, unit);
        Mesh originalMesh = sharedMesh ?? CreateShippingBodyMesh(scene, yUpTabletop);
        MeshFilter filter = scene.AddComponent<MeshFilter>(bodyGo);
        MeshCollider collider = scene.AddComponent<MeshCollider>(bodyGo);
        scene.SetFilterMesh(filter, originalMesh);
        scene.SetColliderMesh(collider, originalMesh);

        (GameObject matGo, Transform matTransform) = scene.CreateGameObject(
            new Vector3(0.225f, 0.9535f, -0.195f)
        );
        scene.SetName(matTransform, "FX_RegisterCounter_counter_mat");
        scene.SetParent(matTransform, unit);
        Station mat = scene.AddComponent<Station>(matGo);
        mat.stationId = "counter_mat";

        var parts = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (
            string name in RightDirectChildren
                .Concat(LeftDirectChildren)
                .Concat(UnmovedDirectChildren)
                .Concat([RegisterPeripheralLayout.BagStandName])
        )
        {
            (GameObject childGo, Transform child) = scene.CreateGameObject();
            scene.SetName(child, name);
            scene.SetParent(child, unit);
            if (name.Contains("slot_Peg", StringComparison.Ordinal))
            {
                scene.AddComponent<ShelfSlot>(childGo);
            }

            parts.Add(name, child);
        }

        return new CounterRig(unit, body, filter, collider, originalMesh, mat, matTransform, parts);
    }

    private static Mesh CreateShippingBodyMesh(
        CounterRuntimeHarness scene,
        bool yUpTabletop = false
    )
    {
        var builder = new StubBodyMeshBuilder();
        builder.AddTabletop(yUpTabletop);
        builder.AddPreservedSubmeshes();
        return scene.RegisterMesh(builder.Build());
    }

    private sealed class StubBodyMeshBuilder
    {
        private readonly List<Vector3> _vertices = [];
        private readonly List<Vector3> _normals = [];
        private readonly List<Vector4> _uvs = [];
        private readonly List<int>[] _submeshes =
        [
            [],
            [],
            [],
            [],
            [],
        ];

        internal void AddTabletop(bool yUpTabletop)
        {
            if (yUpTabletop)
            {
                AddQuad(
                    0,
                    new(-0.82f, 0.95f, -0.33f),
                    new(0.82f, 0.95f, -0.33f),
                    new(0.82f, 0.95f, 0.31f),
                    new(-0.82f, 0.95f, 0.31f),
                    Vector3.up
                );
                AddQuad(
                    0,
                    new(-0.82f, 0.92f, 0.31f),
                    new(0.82f, 0.92f, 0.31f),
                    new(0.82f, 0.92f, -0.33f),
                    new(-0.82f, 0.92f, -0.33f),
                    Vector3.down
                );
                return;
            }

            AddQuad(
                0,
                new(-0.82f, -0.33f, 0.95f),
                new(0.82f, -0.33f, 0.95f),
                new(0.82f, 0.31f, 0.95f),
                new(-0.82f, 0.31f, 0.95f),
                Vector3.forward
            );
            AddQuad(
                0,
                new(-0.82f, 0.31f, 0.92f),
                new(0.82f, 0.31f, 0.92f),
                new(0.82f, -0.33f, 0.92f),
                new(-0.82f, -0.33f, 0.92f),
                Vector3.back
            );
        }

        internal void AddPreservedSubmeshes()
        {
            AddQuad(
                1,
                new(-0.80f, -0.30f, 0f),
                new(0.80f, -0.30f, 0f),
                new(0.80f, -0.30f, 0.92f),
                new(-0.80f, -0.30f, 0.92f),
                Vector3.down
            );
            AddQuad(
                2,
                new(0.19f, -0.305f, 0.185f),
                new(0.61f, -0.305f, 0.185f),
                new(0.61f, -0.305f, 0.779f),
                new(0.19f, -0.305f, 0.779f),
                Vector3.down
            );
            AddQuad(
                3,
                new(-0.61f, -0.305f, 0.185f),
                new(-0.19f, -0.305f, 0.185f),
                new(-0.19f, -0.305f, 0.779f),
                new(-0.61f, -0.305f, 0.779f),
                Vector3.down
            );
            AddQuad(
                4,
                new(-0.45f, 0.05f, 0.72f),
                new(-0.05f, 0.05f, 0.72f),
                new(-0.05f, 0.28f, 0.88f),
                new(-0.45f, 0.28f, 0.88f),
                Vector3.up
            );
        }

        internal CounterRuntimeHarness.StubMeshData Build()
        {
            var data = new CounterRuntimeHarness.StubMeshData
            {
                Name = "FX_RegisterCounter_Body",
                IsReadable = true,
                Vertices = _vertices.ToArray(),
                Normals = _normals.ToArray(),
                SubMeshCount = 5,
                Bounds = new Bounds(
                    new Vector3(0f, 0.475f, 0.475f),
                    new Vector3(1.64f, 0.95f, 0.95f)
                ),
            };
            data.Uvs[0] = _uvs.ToArray();
            for (int s = 0; s < 5; s++)
            {
                data.Triangles[s] = _submeshes[s].ToArray();
            }

            return data;
        }

        private void AddQuad(int submesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            int i0 = _vertices.Count;
            _vertices.Add(a);
            _vertices.Add(b);
            _vertices.Add(c);
            _vertices.Add(d);
            _normals.Add(n);
            _normals.Add(n);
            _normals.Add(n);
            _normals.Add(n);
            _uvs.Add(new Vector4(0.1f, 0.1f, 0f, 0f));
            _uvs.Add(new Vector4(0.9f, 0.1f, 0f, 0f));
            _uvs.Add(new Vector4(0.9f, 0.9f, 0f, 0f));
            _uvs.Add(new Vector4(0.1f, 0.9f, 0f, 0f));
            _submeshes[submesh].Add(i0);
            _submeshes[submesh].Add(i0 + 1);
            _submeshes[submesh].Add(i0 + 2);
            _submeshes[submesh].Add(i0);
            _submeshes[submesh].Add(i0 + 2);
            _submeshes[submesh].Add(i0 + 3);
        }
    }
}
