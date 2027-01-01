using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Exterior;
using Hshop.Game;
using Hshop.UI.ViewModels;
using Mono.Cecil;
using MonoMod.Utils;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Xunit;
using CecilCode = Mono.Cecil.Cil.OpCodes;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RenderBudgetDispatchTests
{
    private const string Owner = "com.dojinshishop.zeroday.visualrendering";
    private const string Foreign = "tests.render-budget.foreign";
    private static UniversalRenderPipelineAsset? s_pipeline;
    private static Vector3 s_cameraPosition;
    private static bool s_glassOff;
    private static bool s_glassCameraInRoom;
    private static QualityPreset s_quality;
    private static int s_movingInterval;
    private static int s_stillInterval;
    private static BeforeBudget? s_prefix;

    private delegate void BeforeBudget(
        HsRenderBudget __instance,
        out RenderBudgetPatches.NativeDistances? __state
    );

    [Fact]
    public void ShippingLateUpdateKeepsNativeShadowFadeAndRestoresIndoorSettingsOnExitAndUnload() =>
        VerifyIndoorEntryExitAndUnload(2.4f, 1.5f, Expansion.None);

    [Theory]
    [InlineData(8.3f, 1.5f, Expansion.Annex)]
    [InlineData(2.4f, 3.3f, Expansion.F2)]
    [InlineData(2.4f, 4.9f, Expansion.F2)]
    public void ShippingLateUpdateRestoresIndoorSettingsInUnlockedExpansionsWithGlassOff(
        float blenderX,
        float height,
        Expansion needs
    ) => VerifyIndoorEntryExitAndUnload(blenderX, height, needs);

    private static void VerifyIndoorEntryExitAndUnload(
        float blenderX,
        float height,
        Expansion needs
    )
    {
        var shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.cam = FakeUnityObject.CreateLive<Camera>();
        using IDisposable shopInstance = UnityRuntimeStubs.UseShopInstance(shop);
        using TeardownScope state = CaptureState();
        using var data = new TemporaryDirectory();
        VisualRenderingModule module = new();
        module.Bind(
            new BepInExModConfig(new ConfigFile(Path.Combine(data.Path, "visual.cfg"), false))
        );
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        state.Register(static () =>
        {
            s_pipeline = null;
            s_prefix = null;
        });

        MethodInfo target = AccessTools.DeclaredMethod(
            typeof(HsRenderBudget),
            nameof(HsRenderBudget.LateUpdate)
        );
        using var compilation = new ManagedPatchCompilation(target);
        using var foreign = new ExactPatchScope(Foreign);
        foreign.Patch(target, transpiler: Hook(nameof(ReplaceShippingEngineCalls)));
        using PatchLease lease = InstallWithEngineStubs(module, target);
        var budget = FakeUnityObject.CreateLive<HsRenderBudget>();

        Action<HsRenderBudget> lateUpdate = compilation.GetWrapper<Action<HsRenderBudget>>();
        var inside = HsAxes.FromBlender(blenderX, 1f, height);
        var outside = HsAxes.FromBlender(blenderX, -1f, height);

        s_cameraPosition = outside;
        lateUpdate(budget);
        Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));

        s_cameraPosition = inside;
        if (needs != Expansion.None)
        {
            lateUpdate(budget);
            Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));
            ShopStage.Instance.expansions = needs;
        }

        lateUpdate(budget);
        Assert.True(StockBatcher.ShadowDistance > urp.shadowDistance);
        Assert.Equal(4f, HsRenderBudget.StockShadowDistance);
        Assert.Equal(6f, HsRenderBudget.SmallCasterDistance);
        Assert.Equal((4096, 6, 4, 8, 8), CurrentLimits(urp));

        s_cameraPosition = outside;
        lateUpdate(budget);
        Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));

        s_cameraPosition = inside;
        lateUpdate(budget);
        Assert.Equal((4096, 6, 4, 8, 8), CurrentLimits(urp));
        lease.Dispose();

        Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));
        Assert.Equal(4f, StockBatcher.ShadowDistance);
        Assert.Equal(new[] { Foreign }, Harmony.GetPatchInfo(target).Owners);
        compilation.GetWrapper<Action<HsRenderBudget>>()(budget);
        Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));
        Assert.True(s_glassOff);
        Assert.False(s_glassCameraInRoom);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MediumPresetRestoresItsOwnLightsAfterHighIndoorLease(bool runIndoorFrame)
    {
        using TeardownScope state = CaptureState();
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        state.Register(static () => s_pipeline = null);
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var update = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(IndoorBudgetLease),
                    nameof(IndoorBudgetLease.Update)
                ),
                compiled
            )
            .CreateDelegate<Action<UniversalRenderPipelineAsset, bool>>();
        var restore = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(IndoorBudgetLease),
                    nameof(IndoorBudgetLease.Restore)
                ),
                compiled
            )
            .CreateDelegate<Action>();
        state.Register(restore);
        update(urp, true);
        Assert.Equal((4096, 6, 4, 8, 8), CurrentLimits(urp));

        // Replay the three lease-owned writes from the shipping HsQuality.Apply.
        s_quality = QualityPreset.Medium;
        urp.additionalLightsShadowmapResolution = 2048;
        urp.maxAdditionalLightsCount = 6;
        s_movingInterval = 6;
        if (runIndoorFrame)
        {
            update(urp, true);
            Assert.Equal((2048, 6, 4, 8, 8), CurrentLimits(urp));
            update(urp, false);
        }
        else
        {
            restore();
        }

        Assert.Equal((2048, 6, -1, 6, 4), CurrentLimits(urp));
    }

    private static PatchLease InstallWithEngineStubs(
        VisualRenderingModule module,
        MethodInfo target
    )
    {
        PatchPlan native = module.CreatePatchPlan();
        var plan = new PatchPlan(native.BindAdmission);
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        foreach (PatchPlan.PatchTarget entry in native.Capture())
        {
            HarmonyMethod? prefix = entry.Prefix;
            HarmonyMethod? finalizer = entry.Finalizer;
            if (Equals(target, entry.Original))
            {
                s_prefix = CompileAdapter(prefix!.method, compiled).CreateDelegate<BeforeBudget>();
                prefix = Hook(nameof(BeforeWithEngineStubs));
                finalizer = Hook(nameof(AfterWithEngineStubs));
            }

            plan.Patch(entry.Original, prefix, entry.Postfix, entry.Transpiler, finalizer);
        }

        var restore = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(IndoorBudgetLease),
                    nameof(IndoorBudgetLease.Restore)
                ),
                compiled
            )
            .CreateDelegate<Action>();
        return PatchInstaller.Install(
            Owner,
            plan,
            scope =>
            {
                module.Activate(scope);
                scope.Register(restore);
            }
        );
    }

    private static void BeforeWithEngineStubs(
        HsRenderBudget __instance,
        out RenderBudgetPatches.NativeDistances? __state
    ) => s_prefix!(__instance, out __state);

    private static Exception? AfterWithEngineStubs(
        RenderBudgetPatches.NativeDistances? __state,
        Exception? __exception,
        bool __runOriginal
    ) => RenderBudgetPatches.AfterLateUpdate(__state, __exception, __runOriginal);

    private static MethodInfo CompileAdapter(
        MethodInfo method,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        if (compiled.TryGetValue(method, out MethodInfo? existing))
        {
            return existing;
        }

        using var definition = new DynamicMethodDefinition(method);
        foreach (var instruction in definition.Definition.Body.Instructions)
        {
            if (
                instruction.Operand is FieldReference field
                && EngineField(field) is { } replacement
            )
            {
                instruction.Operand = definition.Module.ImportReference(replacement);
            }
            else if (
                instruction.Operand is MethodReference call
                && EngineCall(call, compiled) is { } stub
            )
            {
                instruction.Operand = definition.Module.ImportReference(stub);
                instruction.OpCode = CecilCode.Call;
            }
        }

        MethodInfo wrapper = definition.Generate();
        compiled.Add(method, wrapper);
        return wrapper;
    }

    private static FieldInfo? EngineField(FieldReference field)
    {
        string? stub = (field.DeclaringType.Name, field.Name) switch
        {
            (nameof(HsGlassReflections), nameof(HsGlassReflections.CameraInRoom)) => nameof(
                s_glassCameraInRoom
            ),
            ("PlanarReflection", "InsideInterval") => nameof(s_movingInterval),
            ("PlanarReflection", "StillInterval") => nameof(s_stillInterval),
            _ => null,
        };
        return stub is null
            ? null
            : AccessTools.DeclaredField(typeof(RenderBudgetDispatchTests), stub);
    }

    private static MethodInfo? EngineCall(
        MethodReference call,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        string? stub = (call.DeclaringType.Name, call.Name) switch
        {
            (_, "get_currentRenderPipeline") or (nameof(HsQuality), "get_Urp") => nameof(
                CurrentPipeline
            ),
            (nameof(HsQuality), "get_Current") => nameof(CurrentQuality),
            (nameof(QualitySettings), "get_shadowDistance") => nameof(FallbackShadowDistance),
            (nameof(Component), "get_transform") => nameof(NoTransform),
            (nameof(Transform), "get_position") => nameof(CameraPosition),
            (nameof(HsGlassReflections), "set_Off") => nameof(SetGlassOff),
            (nameof(UnityEngine.Object), "FindObjectsByType") => nameof(NoGlassCaptures),
            _ => null,
        };

        if (stub is not null)
        {
            return AccessTools.DeclaredMethod(typeof(RenderBudgetDispatchTests), stub);
        }

        Type? nested = (call.DeclaringType.Name, call.Name) switch
        {
            (nameof(IndoorBudgetLease), not "get_Active") => typeof(IndoorBudgetLease),
            (nameof(RenderBudgetPatches), "CameraInShop") => typeof(RenderBudgetPatches),
            _ => null,
        };
        return nested is null
            ? null
            : CompileAdapter(AccessTools.DeclaredMethod(nested, call.Name), compiled);
    }

    private static UniversalRenderPipelineAsset CreatePipeline()
    {
        var urp = FakeUnityObject.CreateLive<UniversalRenderPipelineAsset>();
        urp.shadowDistance = 18f;
        urp.additionalLightsShadowmapResolution = 8192;
        urp.maxAdditionalLightsCount = 8;
        return urp;
    }

    private static TeardownScope CaptureState()
    {
        var cleanup = new TeardownScope();
        ConfigEntry<bool>? shadows = VisualRenderingModule.SmoothShadows;
        ConfigEntry<bool>? sky = VisualRenderingModule.DarkenSky;
        ConfigEntry<bool>? indoor = VisualRenderingModule.IndoorBudget;
        Vector3 cameraPosition = s_cameraPosition;
        bool glassOff = s_glassOff;
        bool glassCameraInRoom = s_glassCameraInRoom;
        QualityPreset quality = s_quality;
        ShopStage stage = ShopStage.Instance;
        bool enabled = HsRenderBudget.Enabled;
        float stock = HsRenderBudget.StockShadowDistance;
        float small = HsRenderBudget.SmallCasterDistance;
        float batcher = StockBatcher.ShadowDistance;
        int slots = HsRenderBudget.ShadowSlotsOverride;
        int moving = s_movingInterval;
        int still = s_stillInterval;
        cleanup.Register(() =>
        {
            s_cameraPosition = cameraPosition;
            s_glassOff = glassOff;
            s_glassCameraInRoom = glassCameraInRoom;
            s_quality = quality;
            FakeUnityObject.SetStaticProperty(typeof(ShopStage), nameof(ShopStage.Instance), stage);
            HsRenderBudget.Enabled = enabled;
            HsRenderBudget.StockShadowDistance = stock;
            HsRenderBudget.SmallCasterDistance = small;
            StockBatcher.ShadowDistance = batcher;
            HsRenderBudget.ShadowSlotsOverride = slots;
            s_movingInterval = moving;
            s_stillInterval = still;
            VisualRenderingModule.SmoothShadows = shadows;
            VisualRenderingModule.DarkenSky = sky;
            VisualRenderingModule.IndoorBudget = indoor;
        });

        HsRenderBudget.Enabled = true;
        HsRenderBudget.StockShadowDistance = 4f;
        HsRenderBudget.SmallCasterDistance = 6f;
        StockBatcher.ShadowDistance = 4f;
        HsRenderBudget.ShadowSlotsOverride = -1;
        s_movingInterval = 5;
        s_stillInterval = 4;
        s_quality = QualityPreset.High;
        FakeUnityObject.SetStaticProperty(
            typeof(ShopStage),
            nameof(ShopStage.Instance),
            FakeUnityObject.CreateLive<ShopStage>()
        );
        s_glassOff = false;
        s_glassCameraInRoom = false;
        CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(HsGlassReflections),
                    nameof(HsGlassReflections.SetOff)
                ),
                []
            )
            .CreateDelegate<Action<bool>>()(true);
        return cleanup;
    }

    private static (int, int, int, int, int) CurrentLimits(UniversalRenderPipelineAsset urp) =>
        (
            urp.additionalLightsShadowmapResolution,
            urp.maxAdditionalLightsCount,
            HsRenderBudget.ShadowSlotsOverride,
            s_movingInterval,
            s_stillInterval
        );

    private static HarmonyMethod Hook(string name) => new(typeof(RenderBudgetDispatchTests), name);

    private static UniversalRenderPipelineAsset? CurrentPipeline() => s_pipeline;

    private static QualityPreset CurrentQuality() => s_quality;

    private static void SetGlassOff(bool off) => s_glassOff = off;

    private static HsGlassReflections[] NoGlassCaptures(
        FindObjectsInactive _,
        FindObjectsSortMode __
    ) => [];

    private static Vector3 CameraPosition(Transform _) => s_cameraPosition;

    private static float FallbackShadowDistance() => 18f;

    private static Camera? NoCamera(HsRenderBudget _) => null;

    private static void SkipStreaming(float _) { }

    private static float Clock() => 1f;

    private static Transform? NoTransform(Component _) => null;

    private static Vector3 NoPosition(Transform _) => default;

    private static IEnumerable<CodeInstruction> ReplaceShippingEngineCalls(
        IEnumerable<CodeInstruction> instructions
    )
    {
        foreach (CodeInstruction instruction in instructions)
        {
            string? stub = instruction.operand is MethodInfo method
                ? (method.DeclaringType?.Name, method.Name) switch
                {
                    (nameof(HsRenderBudget), nameof(HsRenderBudget.Cam)) => nameof(NoCamera),
                    (nameof(HsQuality), nameof(HsQuality.TickStreamingBudget)) => nameof(
                        SkipStreaming
                    ),
                    (
                        nameof(Time),
                        "get_unscaledTime"
                            or "get_captureDeltaTime"
                            or "get_unscaledDeltaTime"
                    ) => nameof(Clock),
                    (nameof(Component), "get_transform") => nameof(NoTransform),
                    (nameof(Transform), "get_position") => nameof(NoPosition),
                    _ => null,
                }
                : null;
            if (stub is not null)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(
                    typeof(RenderBudgetDispatchTests),
                    stub
                );
            }

            yield return instruction;
        }
    }
}
