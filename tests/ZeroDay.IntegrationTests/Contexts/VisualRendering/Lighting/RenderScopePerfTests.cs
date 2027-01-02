using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Game;
using Mono.Cecil;
using MonoMod.Utils;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Xunit;
using CecilCode = Mono.Cecil.Cil.OpCodes;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RenderScopePerfTests
{
    private sealed class LightState
    {
        public LightType Type { get; init; } = LightType.Spot;
        public LightShadows Shadows { get; set; } = LightShadows.Soft;
        public float Intensity { get; set; } = 1f;
        public float Range { get; init; } = 10f;
        public float SpotAngle { get; init; } = 60f;
        public bool Enabled { get; init; } = true;
        public Vector3 Position { get; init; }
        public Vector3 Forward { get; init; } = Vector3.down;
        public Transform Transform { get; } = FakeUnityObject.CreateLive<Transform>();
    }

    private delegate bool TryReadLightsDelegate(out Light[] lights);

    private static readonly Dictionary<Light, LightState> s_lights = [];
    private static readonly Dictionary<Transform, LightState> s_byTransform = [];
    private static readonly Dictionary<Transform, Transform?> s_parents = [];
    private static readonly Dictionary<UnityEngine.Object, string> s_names = [];
    private static Light[]? s_sceneLights = [];
    private static Light? s_managedSun;
    private static Camera? s_camera;
    private static Transform? s_cameraTransform;
    private static Vector3 s_cameraPosition;
    private static Vector3 s_cameraForward = Vector3.left;
    private static Plane[] s_frustumPlanes = [];
    private static UniversalRenderPipelineAsset? s_urp;
    private static int s_movingInterval = 5;
    private static int s_stillInterval = 4;

    [Fact]
    public void DimDirectionalHysteresisAvoidsBoundaryChatterSuppressesWhenSustainedAndRestores()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var lowSun = Compile<Func<Light[], bool>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.LowSun),
            compiled
        );
        var suppress = Compile<Action<Light[], float>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.SuppressDimDirectionalShadows),
            compiled
        );
        var restore = Compile<Action>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.Restore),
            compiled
        );

        Light dusk = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.049f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "Dusk"
        );
        SetManagedSun(dusk);
        Light brightLowSun = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.8f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "Sun"
        );

        Assert.False(lowSun([dusk]));
        Assert.True(lowSun([dusk, brightLowSun]));

        // Crossing 0.049 <-> 0.051 resets the hold timer and never chatters shadows.
        suppress([dusk, brightLowSun], 10.00f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        s_lights[dusk].Intensity = 0.051f;
        suppress([dusk, brightLowSun], 10.20f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        s_lights[dusk].Intensity = 0.049f;
        suppress([dusk, brightLowSun], 10.30f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        // Sustained <= 0.05f for >= 0.25s suppresses dusk while leaving bright sun untouched.
        suppress([dusk, brightLowSun], 10.60f);
        Assert.Equal(LightShadows.None, s_lights[dusk].Shadows);
        Assert.Equal(LightShadows.Soft, s_lights[brightLowSun].Shadows);

        restore();
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
        Assert.Equal(LightShadows.Soft, s_lights[brightLowSun].Shadows);
    }

    [Fact]
    public void DimDirectionalTimerResetsOnIneligibleNoneSampleAndMissingDiscovery()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var suppress = Compile<Action<Light[], float>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.SuppressDimDirectionalShadows),
            compiled
        );
        var restore = Compile<Action>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.Restore),
            compiled
        );

        Light dusk = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.049f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "Dusk"
        );
        SetManagedSun(dusk);

        // Exact Astra sequence: Soft 0.049 @ 1.00 -> None 0.051 @ 1.20 -> Soft 0.049 @ 1.30 must NOT suppress at 1.30.
        suppress([dusk], 1.00f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        s_lights[dusk].Shadows = LightShadows.None;
        s_lights[dusk].Intensity = 0.051f;
        suppress([dusk], 1.20f);
        Assert.Equal(LightShadows.None, s_lights[dusk].Shadows);

        s_lights[dusk].Shadows = LightShadows.Soft;
        s_lights[dusk].Intensity = 0.049f;
        suppress([dusk], 1.30f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        // Requires a fresh continuous 0.25s from 1.30s -> stays Soft at 1.54s, suppresses at 1.55s.
        suppress([dusk], 1.54f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
        suppress([dusk], 1.55f);
        Assert.Equal(LightShadows.None, s_lights[dusk].Shadows);
        restore();
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);

        // Missing from a complete discovery also clears the timer.
        suppress([], 1.60f);
        suppress([dusk], 1.70f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
        suppress([dusk], 1.94f);
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
        suppress([dusk], 1.95f);
        Assert.Equal(LightShadows.None, s_lights[dusk].Shadows);
        restore();
        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
    }

    [Fact]
    public void UnrecognizedExternalDirectionalLightIsExemptFromSuppressionAndNeverRevertedFromNone()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var suppress = Compile<Action<Light[], float>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.SuppressDimDirectionalShadows),
            compiled
        );
        var restore = Compile<Action>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.Restore),
            compiled
        );

        Light managedSun = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.01f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "ManagedSun"
        );
        Light externalDir = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.01f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "ExternalModDirectional"
        );
        SetManagedSun(managedSun);

        // Sustained dim hold suppresses ONLY managed sun; external directional stays untouched.
        suppress([managedSun, externalDir], 2.00f);
        suppress([managedSun, externalDir], 2.30f);
        Assert.Equal(LightShadows.None, s_lights[managedSun].Shadows);
        Assert.Equal(LightShadows.Soft, s_lights[externalDir].Shadows);

        // Foreign writer explicitly sets external directional to None; Restore MUST NOT revert it to Soft.
        s_lights[externalDir].Shadows = LightShadows.None;
        restore();
        Assert.Equal(LightShadows.Soft, s_lights[managedSun].Shadows);
        Assert.Equal(LightShadows.None, s_lights[externalDir].Shadows);

        // When managed sun is absent, all directional lights are safely exempted.
        s_managedSun = null;
        suppress([managedSun], 3.00f);
        suppress([managedSun], 3.50f);
        Assert.Equal(LightShadows.Soft, s_lights[managedSun].Shadows);
    }

    [Fact]
    public void NewlySpawnedLowSunIsDiscoveredImmediatelyWithoutStaleCacheBlindness()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var readLights = Compile<TryReadLightsDelegate>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.TryReadSceneLights),
            compiled
        );
        var lowSun = Compile<Func<Light[], bool>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.LowSun),
            compiled
        );

        s_sceneLights = [];
        Assert.True(readLights(out Light[] initial));
        Assert.False(lowSun(initial));

        // Spawn a bright low sun 0.1s later — must be detected immediately on the next read.
        Light spawnedSun = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.8f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "SpawnedLowSun"
        );
        s_sceneLights = [spawnedSun];

        Assert.True(readLights(out Light[] updated));
        Assert.True(lowSun(updated));

        // Null discovery result signals incomplete light membership cleanly.
        s_sceneLights = null;
        Assert.False(readLights(out Light[] empty));
        Assert.Empty(empty);
    }

    [Fact]
    public void RestoreIsolatesEarlierRestorerExceptionsAndStillRestoresSuppressedLights()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        var suppress = Compile<Action<Light[], float>>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.SuppressDimDirectionalShadows),
            compiled
        );
        var restore = Compile<Action>(
            typeof(WorldRenderScope),
            nameof(WorldRenderScope.Restore),
            compiled
        );

        Light dusk = RegisterLight(
            new LightState
            {
                Type = LightType.Directional,
                Shadows = LightShadows.Soft,
                Intensity = 0.01f,
                Forward = new Vector3(0f, -0.1f, 1f),
            },
            "Dusk"
        );
        SetManagedSun(dusk);
        suppress([dusk], 1.0f);
        suppress([dusk], 1.5f);
        Assert.Equal(LightShadows.None, s_lights[dusk].Shadows);

        Action saved = WorldRenderScope.s_restoreFigures;
        WorldRenderScope.s_restoreFigures = static () =>
            throw new InvalidOperationException("figure restore failure");
        try
        {
            Assert.Throws<InvalidOperationException>(restore);
        }
        finally
        {
            WorldRenderScope.s_restoreFigures = saved;
        }

        Assert.Equal(LightShadows.Soft, s_lights[dusk].Shadows);
    }

    [Fact]
    public void FilterRankedExcludesExteriorAlleyLightsAfterHoldRestoresNearDoorAndRevalidatesReparent()
    {
        using TeardownScope scope = BeginScope();
        var compiled = new Dictionary<MethodInfo, MethodInfo>();
        using IDisposable shopInstance = ActivateIndoorCameraAndLease(scope, compiled);
        var filterRanked = Compile<Action<HsRenderBudget, Camera, Vector3>>(
            typeof(LocalLightBudget),
            nameof(LocalLightBudget.FilterRanked),
            compiled
        );
        (HsRenderBudget budget, Light alleySpot, Transform interior) = SeedInteriorAndAlleyLights();

        Vector3 deepInside = HsAxes.FromBlender(3.2f, 6.0f, 1.6f);
        s_cameraPosition = deepInside;
        s_cameraForward = Vector3.left;
        s_frustumPlanes = BoxFrustum(
            min: new Vector3(-4.0f, 0.2f, -7.0f),
            max: new Vector3(-1.5f, 3.0f, -5.0f)
        );

        // Initial deep-inside sample starts occlusion hold (exterior light still kept).
        FakeUnityObject.SetField(budget, "budgetClock", 1.0f);
        filterRanked(budget, s_camera!, deepInside);
        Assert.False(WorldRenderScope.StreetVisible);
        Assert.Equal(2, budget.ranked.Count);

        // After 0.35s sustained occlusion away from doorways, Alley_BackDoor is excluded.
        FakeUnityObject.SetField(budget, "budgetClock", 1.4f);
        filterRanked(budget, s_camera!, deepInside);
        Assert.Single(budget.ranked);
        Assert.Equal(0, budget.ranked[0].i);

        // Reparenting the light out of Exterior/AlleyLights immediately restores it even indoors.
        s_parents[s_lights[alleySpot].Transform] = interior;
        ResetRanked(budget);
        FakeUnityObject.SetField(budget, "budgetClock", 1.5f);
        filterRanked(budget, s_camera!, deepInside);
        Assert.Equal(2, budget.ranked.Count);

        // Restore exterior parent, confirm excluded indoors, then approach doorway -> restored immediately.
        Transform alleyLights = FakeUnityObject.CreateLive<Transform>();
        s_names[alleyLights] = "AlleyLights";
        s_parents[s_lights[alleySpot].Transform] = alleyLights;
        ResetRanked(budget);
        FakeUnityObject.SetField(budget, "budgetClock", 1.6f);
        filterRanked(budget, s_camera!, deepInside);
        Assert.Single(budget.ranked);

        Vector3 nearBackDoor = HsAxes.FromBlender(3.2f, 11.4f, 1.6f);
        ResetRanked(budget);
        s_cameraPosition = nearBackDoor;
        s_frustumPlanes = BoxFrustum(
            min: new Vector3(-6.0f, -2.0f, -15.0f),
            max: new Vector3(0.0f, 5.0f, -4.0f)
        );
        FakeUnityObject.SetField(budget, "budgetClock", 1.7f);
        filterRanked(budget, s_camera!, nearBackDoor);
        Assert.True(WorldRenderScope.StreetVisible);
        Assert.Equal(2, budget.ranked.Count);
    }

    private static void ResetRanked(HsRenderBudget budget)
    {
        budget.ranked.Clear();
        budget.ranked.Add((0, 1f));
        budget.ranked.Add((1, 2f));
    }

    private static IDisposable ActivateIndoorCameraAndLease(
        TeardownScope scope,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        var shop = FakeUnityObject.CreateLive<ShopGame>();
        s_camera = FakeUnityObject.CreateLive<Camera>();
        s_cameraTransform = FakeUnityObject.CreateLive<Transform>();
        shop.cam = s_camera;
        IDisposable shopInstance = UnityRuntimeStubs.UseShopInstance(shop);
        s_urp = FakeUnityObject.CreateLive<UniversalRenderPipelineAsset>();
        s_urp.additionalLightsShadowmapResolution = 4096;
        s_urp.maxAdditionalLightsCount = 8;

        var updateLease = Compile<Action<UniversalRenderPipelineAsset, bool>>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Update),
            compiled
        );
        var restoreLease = Compile<Action>(
            typeof(IndoorBudgetLease),
            nameof(IndoorBudgetLease.Restore),
            compiled
        );
        scope.Register(restoreLease);

        PatchAdmission? previousAdmission = VisualRenderingModule.Admission;
        var admission = new PatchAdmission(null);
        admission.Open();
        FakeUnityObject.SetStaticProperty(
            typeof(VisualRenderingModule),
            nameof(VisualRenderingModule.Admission),
            admission
        );
        scope.Register(() =>
            FakeUnityObject.SetStaticProperty(
                typeof(VisualRenderingModule),
                nameof(VisualRenderingModule.Admission),
                previousAdmission!
            )
        );
        updateLease(s_urp, true);
        return shopInstance;
    }

    private static (
        HsRenderBudget Budget,
        Light AlleySpot,
        Transform Interior
    ) SeedInteriorAndAlleyLights()
    {
        Transform exterior = FakeUnityObject.CreateLive<Transform>();
        Transform alleyLights = FakeUnityObject.CreateLive<Transform>();
        Transform interior = FakeUnityObject.CreateLive<Transform>();
        s_names[exterior] = "Exterior";
        s_names[alleyLights] = "AlleyLights";
        s_names[interior] = "Interior";
        s_parents[alleyLights] = exterior;

        Light indoorSpot = RegisterLight(
            new LightState
            {
                Type = LightType.Spot,
                Position = HsAxes.FromBlender(2.2f, 6.0f, 2.4f),
                Forward = Vector3.down,
                Range = 8f,
            },
            "Indoor_Spot",
            parent: interior
        );
        Light alleySpot = RegisterLight(
            new LightState
            {
                Type = LightType.Spot,
                Position = new Vector3(-3.2f, 2.9f, -12.25f),
                Forward = Vector3.down,
                Range = 11.2f,
            },
            "Alley_BackDoor",
            parent: alleyLights
        );
        return (CreateBudget(indoorSpot, alleySpot), alleySpot, interior);
    }

    private static HsRenderBudget CreateBudget(params Light[] lights)
    {
        var budget = FakeUnityObject.CreateLive<HsRenderBudget>();
        var list = new List<HsRenderBudget.Lit>(lights.Length);
        var ranked = new List<(int i, float score)>(lights.Length);
        for (int i = 0; i < lights.Length; i++)
        {
            list.Add(new HsRenderBudget.Lit { l = lights[i] });
            ranked.Add((i, i + 1f));
        }

        FakeUnityObject.SetField(budget, "lights", list);
        FakeUnityObject.SetField(budget, "ranked", ranked);
        return budget;
    }

    private static Plane[] BoxFrustum(Vector3 min, Vector3 max) =>
        [
            new(Vector3.right, -min.x),
            new(Vector3.left, max.x),
            new(Vector3.up, -min.y),
            new(Vector3.down, max.y),
            new(Vector3.forward, -min.z),
            new(Vector3.back, max.z),
        ];

    private static Light RegisterLight(LightState state, string name, Transform? parent = null)
    {
        Light light = FakeUnityObject.CreateLive<Light>();
        s_lights[light] = state;
        s_byTransform[state.Transform] = state;
        s_names[light] = name;
        s_names[state.Transform] = name;
        s_parents[state.Transform] = parent;
        return light;
    }

    private static void SetManagedSun(Light sun) => s_managedSun = sun;

    private static TeardownScope BeginScope()
    {
        var scope = new TeardownScope();
        ShopStage previousStage = ShopStage.Instance;
        Func<Light?> previousSunProvider = WorldRenderScope.s_managedSunProvider;
        bool previousEnabled = HsRenderBudget.Enabled;
        int previousSlots = HsRenderBudget.ShadowSlotsOverride;
        HsRenderBudget.Enabled = true;
        s_managedSun = null;
        WorldRenderScope.s_managedSunProvider = static () => s_managedSun;
        FakeUnityObject.SetStaticProperty(
            typeof(ShopStage),
            nameof(ShopStage.Instance),
            FakeUnityObject.CreateLive<ShopStage>()
        );
        scope.Register(() =>
        {
            s_lights.Clear();
            s_byTransform.Clear();
            s_parents.Clear();
            s_names.Clear();
            s_sceneLights = [];
            s_managedSun = null;
            s_camera = null;
            s_cameraTransform = null;
            s_frustumPlanes = [];
            s_urp = null;
            HsRenderBudget.Enabled = previousEnabled;
            HsRenderBudget.ShadowSlotsOverride = previousSlots;
            WorldRenderScope.s_managedSunProvider = previousSunProvider;
            FakeUnityObject.SetStaticProperty(
                typeof(ShopStage),
                nameof(ShopStage.Instance),
                previousStage
            );
            WorldRenderScope.Reset();
            LocalLightBudget.Reset();
        });
        return scope;
    }

    private static TDelegate Compile<TDelegate>(
        Type owner,
        string methodName,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
        where TDelegate : Delegate =>
        CompileAdapter(AccessTools.DeclaredMethod(owner, methodName), compiled)
            .CreateDelegate<TDelegate>();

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
            if (instruction.Operand is FieldReference field && EngineField(field) is { } fieldStub)
            {
                instruction.Operand = definition.Module.ImportReference(fieldStub);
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

        MethodInfo generated = definition.Generate();
        compiled[method] = generated;
        return generated;
    }

    private static FieldInfo? EngineField(FieldReference field)
    {
        string? name = (field.DeclaringType.Name, field.Name) switch
        {
            ("PlanarReflection", "InsideInterval") => nameof(s_movingInterval),
            ("PlanarReflection", "StillInterval") => nameof(s_stillInterval),
            _ => null,
        };
        return name is null ? null : AccessTools.DeclaredField(typeof(RenderScopePerfTests), name);
    }

    private static MethodInfo? EngineCall(
        MethodReference call,
        Dictionary<MethodInfo, MethodInfo> compiled
    )
    {
        string? stub = (call.DeclaringType.Name, call.Name) switch
        {
            (nameof(Light), "get_type") => nameof(GetLightType),
            (nameof(Light), "get_shadows") => nameof(GetLightShadows),
            (nameof(Light), "set_shadows") => nameof(SetLightShadows),
            (nameof(Light), "get_intensity") => nameof(GetLightIntensity),
            (nameof(Light), "get_range") => nameof(GetLightRange),
            (nameof(Light), "get_spotAngle") => nameof(GetLightSpotAngle),
            (nameof(Light), "get_bakingOutput") => nameof(GetBakingOutput),
            (nameof(Behaviour), "get_isActiveAndEnabled") => nameof(IsBehaviourActive),
            (nameof(Component), "get_transform") => nameof(GetTransform),
            (nameof(Transform), "get_position") => nameof(GetPosition),
            (nameof(Transform), "get_forward") => nameof(GetForward),
            (nameof(Transform), "get_parent") => nameof(GetParent),
            (nameof(UnityEngine.Object), "get_name") => nameof(GetObjectName),
            (nameof(UnityEngine.Object), "FindObjectsByType") => nameof(FindSceneLights),
            (nameof(Camera), "get_cameraType") => nameof(GetCameraType),
            (nameof(Camera), "get_targetTexture") => nameof(GetCameraTarget),
            (nameof(InspectMode), "get_Active") => nameof(NoInspectMode),
            (nameof(GeometryUtility), nameof(GeometryUtility.CalculateFrustumPlanes)) => nameof(
                FillFrustumPlanes
            ),
            (nameof(HsQuality), "get_Current") => nameof(CurrentQuality),
            (nameof(HsQuality), "get_Urp") => nameof(CurrentUrp),
            _ => null,
        };
        if (stub is not null)
        {
            return AccessTools.DeclaredMethod(typeof(RenderScopePerfTests), stub);
        }

        Type? nested = (call.DeclaringType.Name, call.Name) switch
        {
            (
                nameof(WorldRenderScope),
                "CastsShadows"
                    or "IsManagedSunDirectional"
                    or "IsWorldCamera"
                    or "ReadFrustum"
                    or "EvaluatePortals"
                    or "Restore"
                    or "RestoreStreetRenderers"
                    or "RestoreHiddenCasters"
                    or "RestoreSuppressedLights"
                    or "RestoreShadowDistance"
                    or "PruneDimTimers"
            ) => typeof(WorldRenderScope),
            (
                nameof(LocalLightBudget),
                "IsExteriorLight"
                    or "HasExteriorAncestor"
                    or "ShouldExcludeExteriorLights"
            ) => typeof(LocalLightBudget),
            (nameof(IndoorBudgetLease), not "get_Active") => typeof(IndoorBudgetLease),
            _ => null,
        };
        return nested is null
            ? null
            : CompileAdapter(AccessTools.DeclaredMethod(nested, call.Name), compiled);
    }

    private static LightType GetLightType(Light light) => s_lights[light].Type;

    private static LightShadows GetLightShadows(Light light) => s_lights[light].Shadows;

    private static void SetLightShadows(Light light, LightShadows value) =>
        s_lights[light].Shadows = value;

    private static float GetLightIntensity(Light light) => s_lights[light].Intensity;

    private static float GetLightRange(Light light) => s_lights[light].Range;

    private static float GetLightSpotAngle(Light light) => s_lights[light].SpotAngle;

    private static LightBakingOutput GetBakingOutput(Light _) => default;

    private static bool IsBehaviourActive(Behaviour behaviour) =>
        behaviour is Light light && s_lights[light].Enabled;

    private static Transform? GetTransform(Component component) =>
        component is Light light ? s_lights[light].Transform
        : ReferenceEquals(component, s_camera) ? s_cameraTransform
        : null;

    private static Vector3 GetPosition(Transform transform) =>
        s_byTransform.TryGetValue(transform, out LightState? state)
            ? state.Position
            : s_cameraPosition;

    private static Vector3 GetForward(Transform transform) =>
        s_byTransform.TryGetValue(transform, out LightState? state)
            ? state.Forward
            : s_cameraForward;

    private static Transform? GetParent(Transform transform) =>
        s_parents.TryGetValue(transform, out Transform? parent) ? parent : null;

    private static string GetObjectName(UnityEngine.Object obj) =>
        s_names.TryGetValue(obj, out string? name) ? name : "";

    private static Light[]? FindSceneLights(FindObjectsSortMode _) => s_sceneLights;

    private static CameraType GetCameraType(Camera _) => CameraType.Game;

    private static RenderTexture? GetCameraTarget(Camera _) => null;

    private static InspectMode? NoInspectMode() => null;

    private static void FillFrustumPlanes(Camera _, Plane[] planes)
    {
        for (int i = 0; i < planes.Length && i < s_frustumPlanes.Length; i++)
        {
            planes[i] = s_frustumPlanes[i];
        }
    }

    private static Hshop.UI.ViewModels.QualityPreset CurrentQuality() =>
        Hshop.UI.ViewModels.QualityPreset.High;

    private static UniversalRenderPipelineAsset? CurrentUrp() => s_urp;
}
