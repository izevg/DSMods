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
    private static string? s_requestedScene;
    private static RenderTexture? s_targetTexture;
    private static InspectMode? s_inspectMode;
    private static Dictionary<Light, UniversalAdditionalLightData>? s_lightData;
    private static Dictionary<Transform, Vector3>? s_lightPositions;
    private static Dictionary<Component, Transform>? s_lightTransforms;
    private static Transform? s_worldTransform;
    private static Transform? s_streetTransform;
    private static Transform? s_buildingsTransform;
    private static MeshRenderer[]? s_streetRenderers;
    private static MeshRenderer[]? s_buildingRenderers;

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
        Assert.Equal(4f, StockBatcher.ShadowDistance);
        Assert.Equal(4f, HsRenderBudget.StockShadowDistance);
        Assert.Equal(6f, HsRenderBudget.SmallCasterDistance);
        Assert.Equal((8192, 6, 4, 8, 8), CurrentLimits(urp));

        s_cameraPosition = outside;
        lateUpdate(budget);
        Assert.Equal((8192, 8, -1, 5, 4), CurrentLimits(urp));

        s_cameraPosition = inside;
        lateUpdate(budget);
        Assert.Equal((8192, 6, 4, 8, 8), CurrentLimits(urp));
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
        var observe = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(IndoorBudgetLease),
                    nameof(IndoorBudgetLease.ObserveAtlas)
                ),
                compiled
            )
            .CreateDelegate<Action<int, bool>>();
        observe(128, true);
        Assert.Equal((8192, 6, 4, 8, 8), CurrentLimits(urp));
        observe(64, true);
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

    [Fact]
    public void WorldRenderScopeDiscoversExteriorStreetGroupsInShopScene()
    {
        using TeardownScope state = CaptureState();
        s_requestedScene = null;
        s_worldTransform = FakeUnityObject.CreateLive<Transform>();
        s_streetTransform = FakeUnityObject.CreateLive<Transform>();
        s_buildingsTransform = FakeUnityObject.CreateLive<Transform>();
        s_streetRenderers = [FakeUnityObject.CreateLive<MeshRenderer>()];
        s_buildingRenderers = [FakeUnityObject.CreateLive<MeshRenderer>()];
        state.Register(() =>
        {
            s_requestedScene = null;
            s_worldTransform = null;
            s_streetTransform = null;
            s_buildingsTransform = null;
            s_streetRenderers = null;
            s_buildingRenderers = null;
            WorldRenderScope.Reset();
        });

        var scan = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(WorldRenderScope),
                    nameof(WorldRenderScope.ScanStreetGroups)
                ),
                []
            )
            .CreateDelegate<Action>();
        scan();

        Assert.Equal(HsFirstScene.ShopScene, s_requestedScene);
        Assert.Equal("Shop", s_requestedScene);
        Assert.Equal(2, WorldRenderScope.StreetRendererCount);
    }

    [Fact]
    public void AllocateTiersAccountsExactMediumTileCostAndKeepsAllFourNewMapsWithFourFadingMaps()
    {
        using TeardownScope state = CaptureState();
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        s_lightData = [];
        s_lightPositions = [];
        s_lightTransforms = [];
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
        state.Register(() =>
        {
            s_pipeline = null;
            s_lightData = null;
            s_lightPositions = null;
            s_lightTransforms = null;
            LocalLightBudget.Reset();
            restore();
        });
        update(urp, true);

        var budget = FakeUnityObject.CreateLive<HsRenderBudget>();
        FakeUnityObject.SetField(budget, "lights", new List<HsRenderBudget.Lit>());
        FakeUnityObject.SetField(budget, "ranked", new List<(int i, float score)>());
        FakeUnityObject.SetField(budget, "keep", new HashSet<int>());
        FakeUnityObject.SetField(budget, "fresh", new List<int>());
        FakeUnityObject.SetField(budget, "sharpSet", new HashSet<int>());
        FakeUnityObject.SetField(budget, "lowSet", new HashSet<int>());
        for (int i = 0; i < 4; i++)
        {
            var light = FakeUnityObject.CreateLive<Light>();
            var transform = FakeUnityObject.CreateLive<Transform>();
            var data = FakeUnityObject.CreateLive<UniversalAdditionalLightData>();
            s_lightTransforms[light] = transform;
            s_lightPositions[transform] = new Vector3(4f, 0f, i * 0.25f);
            s_lightData[light] = data;
            budget.lights.Add(new HsRenderBudget.Lit { l = light });
            budget.ranked.Add((i, 4f + i * 0.1f));
            budget.keep.Add(i);
            budget.fresh.Add(i);
            budget.sharpSet.Add(i);
        }

        var allocate = CompileAdapter(
                AccessTools.DeclaredMethod(
                    typeof(LocalLightBudget),
                    nameof(LocalLightBudget.AllocateTiers)
                ),
                compiled
            )
            .CreateDelegate<
                Func<HsRenderBudget, Vector3, float, int, int, int, int, int, int, int>
            >();

        int activeTiles = allocate(budget, Vector3.zero, 10f, 16, 4, 1, 64, 16, 64);
        Assert.Equal(16, activeTiles);
        Assert.Equal(32, activeTiles + 16);
        Assert.Equal(4, budget.keep.Count);
        Assert.Empty(budget.sharpSet);

        int trimmedTiles = allocate(budget, Vector3.zero, 10.5f, 16, 4, 1, 64, 52, 64);
        Assert.Equal(12, trimmedTiles);
        Assert.Equal(3, budget.keep.Count);
    }

    [Fact]
    public void FarShadowLowSetLightStaysLowTierAndMatchesAccountedTiles()
    {
        using TeardownScope state = CaptureState();
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        s_lightData = [];
        s_lightPositions = [];
        s_lightTransforms = [];
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var update = CompileMethod<Action<UniversalRenderPipelineAsset, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Update),
            compiled
        );
        var restore = CompileMethod<Action>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Restore),
            compiled
        );
        var allocate = CompileMethod<
            Func<HsRenderBudget, Vector3, float, int, int, int, int, int, int, int>
        >(typeof(LocalLightBudget), nameof(LocalLightBudget.AllocateTiers), compiled);
        var desiredTier = CompileMethod<Func<UniversalAdditionalLightData, int, int>>(
            typeof(LocalLightBudget),
            nameof(LocalLightBudget.DesiredTier),
            compiled
        );
        state.Register(() =>
        {
            s_pipeline = null;
            s_lightData = null;
            s_lightPositions = null;
            s_lightTransforms = null;
            LocalLightBudget.Reset();
            restore();
        });
        update(urp, true);

        HsRenderBudget budget = CreateSpotBudget(5, out UniversalAdditionalLightData[] lightData);
        // Seed all 5 spots as Medium on an earlier tick, then move spot 4 into lowSet (-hsFarShadows 1).
        Assert.Equal(20, allocate(budget, Vector3.zero, 10f, 16, 4, 1, 64, 0, 80));
        budget.lowSet.Add(4);

        int activeTiles = allocate(budget, Vector3.zero, 10.5f, 16, 4, 1, 64, 0, 65);
        Assert.Equal(17, activeTiles);
        Assert.Equal(1, desiredTier(lightData[0], 1));
        Assert.Equal(1, desiredTier(lightData[1], 1));
        Assert.Equal(1, desiredTier(lightData[2], 1));
        Assert.Equal(1, desiredTier(lightData[3], 1));
        Assert.Equal(0, desiredTier(lightData[4], 0));
    }

    private static HsRenderBudget CreateSpotBudget(
        int count,
        out UniversalAdditionalLightData[] lightData
    )
    {
        var budget = FakeUnityObject.CreateLive<HsRenderBudget>();
        FakeUnityObject.SetField(budget, "lights", new List<HsRenderBudget.Lit>());
        FakeUnityObject.SetField(budget, "ranked", new List<(int i, float score)>());
        FakeUnityObject.SetField(budget, "keep", new HashSet<int>());
        FakeUnityObject.SetField(budget, "fresh", new List<int>());
        FakeUnityObject.SetField(budget, "sharpSet", new HashSet<int>());
        FakeUnityObject.SetField(budget, "lowSet", new HashSet<int>());
        lightData = new UniversalAdditionalLightData[count];
        for (int i = 0; i < count; i++)
        {
            var light = FakeUnityObject.CreateLive<Light>();
            var transform = FakeUnityObject.CreateLive<Transform>();
            var data = FakeUnityObject.CreateLive<UniversalAdditionalLightData>();
            lightData[i] = data;
            s_lightTransforms![light] = transform;
            s_lightPositions![transform] = new Vector3(4f, 0f, i * 0.25f);
            s_lightData![light] = data;
            budget.lights.Add(new HsRenderBudget.Lit { l = light });
            budget.ranked.Add((i, 4f + i * 0.1f));
            budget.keep.Add(i);
            budget.fresh.Add(i);
            budget.sharpSet.Add(i);
        }

        return budget;
    }

    [Fact]
    public void InspectAndMultiCameraInvalidateStaleAtlasFit()
    {
        var shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.cam = FakeUnityObject.CreateLive<Camera>();
        using IDisposable shopInstance = UnityRuntimeStubs.UseShopInstance(shop);
        using TeardownScope state = CaptureState();
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        s_targetTexture = null;
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var update = CompileMethod<Action<UniversalRenderPipelineAsset, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Update),
            compiled
        );
        var observe = CompileMethod<Action<int, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.ObserveAtlas),
            compiled
        );
        var restore = CompileMethod<Action>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Restore),
            compiled
        );
        var beginContext = CompileMethod<
            Action<UnityEngine.Rendering.ScriptableRenderContext, List<Camera>>
        >(typeof(WorldRenderScope), nameof(WorldRenderScope.BeginContext), compiled);
        var endContext = CompileMethod<
            Action<UnityEngine.Rendering.ScriptableRenderContext, List<Camera>>
        >(typeof(WorldRenderScope), nameof(WorldRenderScope.EndContext), compiled);
        state.Register(() =>
        {
            s_inspectMode = null;
            s_targetTexture = null;
            s_pipeline = null;
            restore();
            WorldRenderScope.Reset();
        });

        update(urp, true);
        observe(64, true);
        Assert.Equal(4096, urp.additionalLightsShadowmapResolution);

        s_inspectMode = FakeUnityObject.CreateLive<InspectMode>();
        update(urp, true);
        Assert.Equal(8192, urp.additionalLightsShadowmapResolution);

        s_inspectMode = null;
        update(urp, true);
        Assert.Equal(8192, urp.additionalLightsShadowmapResolution);

        observe(64, true);
        Assert.Equal(4096, urp.additionalLightsShadowmapResolution);

        var otherCam = FakeUnityObject.CreateLive<Camera>();
        beginContext(default, [shop.cam, otherCam]);
        endContext(default, [shop.cam, otherCam]);
        Assert.Equal(8192, urp.additionalLightsShadowmapResolution);
        update(urp, true);
        Assert.Equal(8192, urp.additionalLightsShadowmapResolution);
    }

    [Fact]
    public void TargetTextureCameraBypassesWorldScopeAndInvalidatesAtlas()
    {
        var shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.cam = FakeUnityObject.CreateLive<Camera>();
        using IDisposable shopInstance = UnityRuntimeStubs.UseShopInstance(shop);
        using TeardownScope state = CaptureState();
        UniversalRenderPipelineAsset urp = CreatePipeline();
        s_pipeline = urp;
        s_targetTexture = null;
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var update = CompileMethod<Action<UniversalRenderPipelineAsset, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Update),
            compiled
        );
        var observe = CompileMethod<Action<int, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.ObserveAtlas),
            compiled
        );
        var restore = CompileMethod<Action>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Restore),
            compiled
        );
        var isWorldCamera = CompileMethod<Func<Camera?, bool>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.IsWorldCamera),
            compiled
        );
        var beginContext = CompileMethod<
            Action<UnityEngine.Rendering.ScriptableRenderContext, List<Camera>>
        >(typeof(WorldRenderScope), nameof(WorldRenderScope.BeginContext), compiled);
        var endContext = CompileMethod<
            Action<UnityEngine.Rendering.ScriptableRenderContext, List<Camera>>
        >(typeof(WorldRenderScope), nameof(WorldRenderScope.EndContext), compiled);
        state.Register(() =>
        {
            s_targetTexture = null;
            s_pipeline = null;
            restore();
            WorldRenderScope.Reset();
        });

        update(urp, true);
        observe(64, true);
        Assert.Equal(4096, urp.additionalLightsShadowmapResolution);
        Assert.True(isWorldCamera(shop.cam));

        s_targetTexture = FakeUnityObject.CreateLive<RenderTexture>();
        Assert.False(isWorldCamera(shop.cam));
        beginContext(default, [shop.cam]);
        endContext(default, [shop.cam]);
        Assert.Equal(8192, urp.additionalLightsShadowmapResolution);
    }

    private static TDelegate CompileMethod<TDelegate>(
        Type type,
        string name,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
        where TDelegate : Delegate =>
        CompileAdapter(AccessTools.DeclaredMethod(type, name), compiled)
            .CreateDelegate<TDelegate>();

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
            (nameof(Component), "get_transform") => nameof(ResolveTransform),
            (nameof(GameObject), "get_transform") => nameof(WorldTransform),
            (nameof(Transform), "get_position") => nameof(ResolvePosition),
            (nameof(Transform), "Find") => nameof(FindChildTransform),
            (nameof(Component), "GetComponentsInChildren") => nameof(GetGroupRenderers),
            (nameof(UnityEngine.Object), "get_name") => nameof(WorldObjectName),
            (nameof(UnityEngine.SceneManagement.SceneManager), "GetSceneByName") => nameof(
                LookupScene
            ),
            (nameof(UnityEngine.SceneManagement.Scene), "IsValid") => nameof(SceneIsValid),
            (nameof(UnityEngine.SceneManagement.Scene), "get_isLoaded") => nameof(SceneIsLoaded),
            (nameof(UnityEngine.SceneManagement.Scene), "GetRootGameObjects") => nameof(
                PopulateSceneRoots
            ),
            (nameof(Camera), "get_cameraType") => nameof(GameCameraType),
            (nameof(Camera), "get_targetTexture") => nameof(CameraTargetTexture),
            (nameof(InspectMode), "get_Active") => nameof(ActiveInspectMode),
            (nameof(Light), "get_type") => nameof(SpotLightType),
            (nameof(Component), "TryGetComponent") => nameof(TryGetLightData),
            (nameof(UniversalAdditionalLightData), "get_additionalLightsShadowResolutionTier") =>
                nameof(HighShadowTier),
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
            (nameof(RenderBudgetPatches), "CameraInShop" or "PositionInShop") =>
                typeof(RenderBudgetPatches),
            (nameof(WorldRenderScope), "AddStreetGroup" or "IsWorldCamera" or "Restore") =>
                typeof(WorldRenderScope),
            (
                nameof(LocalLightBudget),
                "PreviousHigh"
                    or "SelectedSpot"
                    or "ReadTier"
                    or "ClearLowSetTiers"
                    or "CountActiveTiles"
                    or "TrimOverflowFresh"
                    or "KeepTiles"
            ) => typeof(LocalLightBudget),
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

    private static Transform? ResolveTransform(Component component) =>
        s_lightTransforms is not null
        && component is not null
        && s_lightTransforms.TryGetValue(component, out Transform? transform)
            ? transform
            : null;

    private static Vector3 ResolvePosition(Transform transform) =>
        s_lightPositions is not null
        && transform is not null
        && s_lightPositions.TryGetValue(transform, out Vector3 position)
            ? position
            : s_cameraPosition;

    private static Transform? WorldTransform(GameObject _) => s_worldTransform;

    private static Transform? FindChildTransform(Transform _, string name) =>
        name switch
        {
            "world_street" => s_streetTransform,
            "StreetBuildings" => s_buildingsTransform,
            _ => null,
        };

    private static MeshRenderer[] GetGroupRenderers(Component component) =>
        ReferenceEquals(component, s_streetTransform) ? s_streetRenderers ?? []
        : ReferenceEquals(component, s_buildingsTransform) ? s_buildingRenderers ?? []
        : [];

    private static string WorldObjectName(UnityEngine.Object _) => "World";

    private static UnityEngine.SceneManagement.Scene LookupScene(string name)
    {
        s_requestedScene = name;
        return default;
    }

    private static bool SceneIsValid(ref UnityEngine.SceneManagement.Scene _) =>
        string.Equals(s_requestedScene, "Shop", StringComparison.Ordinal);

    private static bool SceneIsLoaded(ref UnityEngine.SceneManagement.Scene _) =>
        string.Equals(s_requestedScene, "Shop", StringComparison.Ordinal);

    private static void PopulateSceneRoots(
        ref UnityEngine.SceneManagement.Scene _,
        List<GameObject> roots
    ) => roots.Add(FakeUnityObject.CreateLive<GameObject>());

    private static CameraType GameCameraType(Camera _) => CameraType.Game;

    private static RenderTexture? CameraTargetTexture(Camera _) => s_targetTexture;

    private static InspectMode? ActiveInspectMode() => s_inspectMode;

    private static LightType SpotLightType(Light _) => LightType.Spot;

    private static bool TryGetLightData(Component component, out UniversalAdditionalLightData data)
    {
        if (
            s_lightData is not null
            && component is Light light
            && s_lightData.TryGetValue(light, out UniversalAdditionalLightData? found)
        )
        {
            data = found;
            return true;
        }

        data = null!;
        return false;
    }

    private static int HighShadowTier(UniversalAdditionalLightData _) => 2;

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
