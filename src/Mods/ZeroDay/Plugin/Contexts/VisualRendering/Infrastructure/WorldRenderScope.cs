using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using DojinshiShop.ZeroDay.Domain.VisualRendering.Portals;
using Hshop;
using Hshop.Build;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using FrustumPlane = System.Numerics.Plane;
using Point3 = System.Numerics.Vector3;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class WorldRenderScope
{
    private const float DimDirectionalIntensityThreshold = 0.05f;
    private const float DimDirectionalHoldSeconds = 0.25f;

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct ActiveShadowLight(
        LightType Type,
        int CullingMask,
        Point3 Position,
        Point3 Forward,
        float Range
    );

    private static readonly Plane[] s_planes = new Plane[6];
    private static readonly FrustumPlane[] s_frustum = new FrustumPlane[6];
    private static readonly List<Renderer> s_street = [];
    private static readonly List<GameObject> s_roots = [];
    private static readonly List<Renderer> s_hiddenStreet = [];
    private static readonly List<(Renderer Renderer, ShadowCastingMode Mode)> s_hiddenCasters = [];
    private static readonly List<(Light Light, LightShadows Shadows)> s_suppressedLights = [];
    private static readonly Dictionary<Light, float> s_dimSince = [];
    private static readonly HashSet<Light> s_activeDimLights = [];
    private static readonly List<Light> s_deadDimKeys = [];
    private static readonly List<ActiveShadowLight> s_shadowLights = [];
    internal static Action s_restoreFigures = FigureRuntime.Restore;
    internal static Func<Light?> s_managedSunProvider = static () =>
        HsTimeOfDay.Instance is { } timeOfDay && timeOfDay != null ? timeOfDay.sun : null;
    private static UniversalRenderPipelineAsset? s_pipeline;
    private static Camera? s_camera;
    private static Camera? s_singleCamera;
    private static Handle s_shadowHandle;
    private static long s_shadowGeneration;
    private static float s_authoredDistance;
    private static float s_writtenDistance;
    private static float s_deepSince = -1f;
    private static float s_streetAbsentSince = -1f;
    private static float s_nextStreetScan;
    private static int s_smallCursor;
    private static int s_stockCursor;
    private static int s_cameraDepth;
    private static int s_contextDepth;

    internal static FrustumPlane[] Frustum => s_frustum;

    internal static bool StreetVisible { get; private set; } = true;

    internal static Point3 Point(Vector3 point) => new(point.x, point.y, point.z);

    internal static int StreetRendererCount => s_street.Count;

    internal static bool IsWorldCamera(Camera? camera) =>
        camera != null
        && camera.cameraType == CameraType.Game
        && camera.targetTexture == null
        && ShopGame.Instance != null
        && camera == ShopGame.Instance.cam
        && InspectMode.Active == null;

    internal static void ReadFrustum(Camera camera)
    {
        GeometryUtility.CalculateFrustumPlanes(camera, s_planes);
        for (int i = 0; i < s_frustum.Length; i++)
        {
            s_frustum[i] = new(Point(s_planes[i].normal), s_planes[i].distance);
        }
    }

    internal static void BeginContext(ScriptableRenderContext _, List<Camera> cameras)
    {
        Restore();
        bool outer = s_contextDepth++ == 0;
        if (outer)
        {
            s_cameraDepth = 0;
        }

        s_singleCamera =
            outer && cameras.Count == 1 && IsWorldCamera(cameras[0]) ? cameras[0] : null;
        if (s_singleCamera == null)
        {
            IndoorBudgetLease.InvalidateAtlas();
        }
    }

    internal static void EndContext(ScriptableRenderContext _, List<Camera> __)
    {
        Restore();
        if (s_contextDepth > 0 && --s_contextDepth == 0)
        {
            s_cameraDepth = 0;
        }

        s_singleCamera = null;
    }

    internal static void BeginCamera(
        Camera camera,
        bool portals,
        bool smallShadows,
        bool figureProxy,
        bool figureVisual,
        string customFigures
    )
    {
        Restore();
        bool primary = s_cameraDepth++ == 0 && s_singleCamera == camera;
        if (!figureProxy && !figureVisual)
        {
            FigureRuntime.Disable();
        }

        if (!primary || !IsWorldCamera(camera) || !RenderBudgetPatches.PositionInShop(camera))
        {
            IndoorBudgetLease.InvalidateAtlas();
            ResetTimers();
            return;
        }

        s_camera = camera;
        ReadFrustum(camera);
        try
        {
            if (HsRenderBudget.Instance != null)
            {
                LocalLightBudget.RefreshView(HsRenderBudget.Instance, camera);
            }

            RenderWorld(camera, portals, smallShadows);
            FigureRuntime.BeginCamera(camera, figureProxy, figureVisual, customFigures);
        }
        catch
        {
            Restore();
            ResetTimers();
            throw;
        }
    }

    internal static PortalView EvaluatePortals(Vector3 eye)
    {
        Expansion expansion = ShopStage.Owned;
        PortalView portals = ShopPortals.Evaluate(
            s_frustum,
            Point(eye),
            (expansion & Expansion.Annex) != Expansion.None,
            (expansion & Expansion.F2) != Expansion.None,
            0.65f
        );
        StreetVisible = portals.Street;
        return portals;
    }

    internal static bool TryReadSceneLights(out Light[] lights)
    {
        Light[]? found = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
        if (found is null)
        {
            lights = [];
            return false;
        }

        lights = found;
        return true;
    }

    private static void RenderWorld(Camera camera, bool portalCulling, bool behindCamera)
    {
        Vector3 eye = camera.transform.position;
        float now = Time.unscaledTime;
        PortalView portals = EvaluatePortals(eye);
        bool indoor = IndoorBudgetLease.Active;
        bool needLights = indoor || behindCamera;
        Light[] lights = [];
        bool lightsComplete = needLights && TryReadSceneLights(out lights);

        if (indoor && lightsComplete)
        {
            SuppressDimDirectionalShadows(lights, now);
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                ObserveAtlas(urp, lights);
                ApplyDistance(urp, lights, portals, now);
            }
        }
        else if (indoor)
        {
            IndoorBudgetLease.InvalidateAtlas();
        }
        else
        {
            s_dimSince.Clear();
        }

        if (portalCulling)
        {
            UpdateStreet(portals.Street, now);
        }

        if (behindCamera && lightsComplete && !portals.Boundary && HsRenderBudget.Instance != null)
        {
            BuildShadowLightView(lights);
            ApplyCasterFlags(HsRenderBudget.Instance, camera);
        }
    }

    internal static bool IsManagedSunDirectional(Light? light)
    {
        Light? managedSun = s_managedSunProvider();
        return light != null && managedSun != null && light == managedSun;
    }

    internal static void SuppressDimDirectionalShadows(Light[] lights, float now)
    {
        s_activeDimLights.Clear();
        foreach (Light light in lights)
        {
            if (
                light == null
                || light.type != LightType.Directional
                || !CastsShadows(light)
                || !IsManagedSunDirectional(light)
                || light.intensity > DimDirectionalIntensityThreshold
            )
            {
                continue;
            }

            s_activeDimLights.Add(light);
            if (!s_dimSince.TryGetValue(light, out float since) || now < since)
            {
                s_dimSince[light] = now;
                continue;
            }

            if (now - since >= DimDirectionalHoldSeconds)
            {
                s_suppressedLights.Add((light, light.shadows));
                light.shadows = LightShadows.None;
            }
        }

        PruneDimTimers();
        s_activeDimLights.Clear();
    }

    private static void PruneDimTimers()
    {
        if (s_dimSince.Count == 0)
        {
            return;
        }

        s_deadDimKeys.Clear();
        foreach (Light light in s_dimSince.Keys)
        {
            if (light == null || !s_activeDimLights.Contains(light))
            {
                s_deadDimKeys.Add(light!);
            }
        }

        for (int i = 0; i < s_deadDimKeys.Count; i++)
        {
            s_dimSince.Remove(s_deadDimKeys[i]);
        }

        s_deadDimKeys.Clear();
    }

    private static void BuildShadowLightView(Light[] lights)
    {
        s_shadowLights.Clear();
        foreach (Light light in lights)
        {
            if (!CastsShadows(light))
            {
                continue;
            }

            Transform pose = light.transform;
            s_shadowLights.Add(
                new ActiveShadowLight(
                    light.type,
                    light.cullingMask,
                    Point(pose.position),
                    Point(pose.forward),
                    light.range
                )
            );
        }
    }

    internal static void EndCamera(ScriptableRenderContext _, Camera camera)
    {
        if (s_cameraDepth > 0)
        {
            s_cameraDepth--;
        }

        if (s_camera == camera)
        {
            Restore();
        }
    }

    internal static void Restore()
    {
        s_shadowLights.Clear();
        try
        {
            s_restoreFigures();
        }
        finally
        {
            try
            {
                RestoreStreetRenderers();
            }
            finally
            {
                try
                {
                    RestoreHiddenCasters();
                }
                finally
                {
                    try
                    {
                        RestoreSuppressedLights();
                    }
                    finally
                    {
                        RestoreShadowDistance();
                    }
                }
            }
        }
    }

    private static void RestoreStreetRenderers()
    {
        for (int i = s_hiddenStreet.Count - 1; i >= 0; i--)
        {
            Renderer renderer = s_hiddenStreet[i];
            s_hiddenStreet.RemoveAt(i);
            if (renderer != null && renderer.forceRenderingOff)
            {
                renderer.forceRenderingOff = false;
            }
        }
    }

    private static void RestoreHiddenCasters()
    {
        for (int i = s_hiddenCasters.Count - 1; i >= 0; i--)
        {
            (Renderer renderer, ShadowCastingMode mode) = s_hiddenCasters[i];
            s_hiddenCasters.RemoveAt(i);
            if (renderer != null && renderer.shadowCastingMode == ShadowCastingMode.Off)
            {
                renderer.shadowCastingMode = mode;
            }
        }
    }

    private static void RestoreSuppressedLights()
    {
        for (int i = s_suppressedLights.Count - 1; i >= 0; i--)
        {
            (Light light, LightShadows shadows) = s_suppressedLights[i];
            s_suppressedLights.RemoveAt(i);
            if (light != null && light.shadows == LightShadows.None)
            {
                light.shadows = shadows;
            }
        }
    }

    private static void RestoreShadowDistance()
    {
        try
        {
            if (
                s_pipeline != null
                && ShadowBudgetAdapter.ShouldRestoreShadowDistance(
                    s_pipeline,
                    s_shadowHandle,
                    s_shadowGeneration,
                    s_writtenDistance,
                    s_authoredDistance,
                    out float restoreTo
                )
            )
            {
                s_pipeline.shadowDistance = restoreTo;
            }
        }
        finally
        {
            s_pipeline = null;
            s_shadowHandle = default;
            s_shadowGeneration = 0;
            s_camera = null;
        }
    }

    internal static void Reset()
    {
        Restore();
        IndoorBudgetLease.InvalidateAtlas();
        ResetTimers();
        s_singleCamera = null;
        s_street.Clear();
        s_dimSince.Clear();
        s_activeDimLights.Clear();
        s_deadDimKeys.Clear();
        s_shadowLights.Clear();
        StreetVisible = true;
        s_nextStreetScan = 0f;
        s_smallCursor = 0;
        s_stockCursor = 0;
        s_contextDepth = 0;
        s_cameraDepth = 0;
    }

    private static void ResetTimers()
    {
        s_deepSince = -1f;
        s_streetAbsentSince = -1f;
        s_dimSince.Clear();
    }

    private static void ObserveAtlas(UniversalRenderPipelineAsset urp, Light[] lights)
    {
        long tiles = 0;
        foreach (Light light in lights)
        {
            if (!CastsShadows(light) || light.type == LightType.Directional)
            {
                continue;
            }

            int tier = light.TryGetComponent(out UniversalAdditionalLightData data)
                ? data.additionalLightsShadowResolutionTier
                : -1;
            int resolution = tier switch
            {
                0 => urp.additionalLightsShadowResolutionTierLow,
                1 => urp.additionalLightsShadowResolutionTierMedium,
                2 => urp.additionalLightsShadowResolutionTierHigh,
                _ => light.shadowCustomResolution > 0
                    ? light.shadowCustomResolution
                    : urp.additionalLightsShadowmapResolution,
            };
            tiles += ShadowAtlasPolicy.Tiles(resolution, light.type == LightType.Point);
        }

        IndoorBudgetLease.ObserveAtlas((int)System.Math.Min(int.MaxValue, tiles), known: true);
    }

    private static bool CastsShadows(Light? light) =>
        light != null
        && light.isActiveAndEnabled
        && light.shadows != LightShadows.None
        && light.bakingOutput.lightmapBakeType != LightmapBakeType.Baked;

    private static void ApplyDistance(
        UniversalRenderPipelineAsset urp,
        Light[] lights,
        PortalView portals,
        float now
    )
    {
        if (portals.Boundary || LowSun(lights))
        {
            s_deepSince = -1f;
            return;
        }

        if (s_deepSince < 0f)
        {
            s_deepSince = now;
        }

        s_authoredDistance = urp.shadowDistance;
        if (
            ShadowBudgetAdapter.TryBeginShadowDistance(
                urp,
                s_authoredDistance,
                now - s_deepSince,
                out float written,
                out Handle handle,
                out long generation
            )
        )
        {
            s_writtenDistance = written;
            s_shadowHandle = handle;
            s_shadowGeneration = generation;
            s_pipeline = urp;
            urp.shadowDistance = s_writtenDistance;
        }
    }

    internal static bool LowSun(Light[] lights)
    {
        foreach (Light light in lights)
        {
            if (
                CastsShadows(light)
                && light.type == LightType.Directional
                && light.intensity > DimDirectionalIntensityThreshold
                && light.transform.forward.y > -0.25f
            )
            {
                return true;
            }
        }

        return false;
    }

    private static void UpdateStreet(bool visible, float now)
    {
        if (visible)
        {
            s_streetAbsentSince = -1f;
            return;
        }

        if (s_streetAbsentSince < 0f)
        {
            s_streetAbsentSince = now;
        }

        if (now - s_streetAbsentSince < 0.3f)
        {
            return;
        }

        if (now >= s_nextStreetScan)
        {
            s_nextStreetScan = now + 3f;
            s_street.Clear();
            ScanStreetGroups();
        }

        foreach (Renderer renderer in s_street)
        {
            if (
                renderer != null
                && !renderer.forceRenderingOff
                && renderer.shadowCastingMode == ShadowCastingMode.Off
            )
            {
                renderer.forceRenderingOff = true;
                s_hiddenStreet.Add(renderer);
            }
        }
    }

    internal static void ScanStreetGroups()
    {
        Scene scene = SceneManager.GetSceneByName(HsFirstScene.ShopScene);
        if (!scene.IsValid() || !scene.isLoaded)
        {
            return;
        }

        scene.GetRootGameObjects(s_roots);
        foreach (GameObject root in s_roots)
        {
            if (string.Equals(root.name, "World", System.StringComparison.Ordinal))
            {
                AddStreetGroup(root.transform.Find("world_street"));
                AddStreetGroup(root.transform.Find("StreetBuildings"));
                break;
            }
        }

        s_roots.Clear();
    }

    private static void AddStreetGroup(Transform? group)
    {
        if (group != null)
        {
            s_street.AddRange(group.GetComponentsInChildren<MeshRenderer>());
        }
    }

    private static void ApplyCasterFlags(HsRenderBudget budget, Camera camera)
    {
        var cameraPlane = new Plane(camera.transform.forward, camera.transform.position);
        var behind = new FrustumPlane(Point(cameraPlane.normal), cameraPlane.distance);
        int counts = budget.small.Count;
        for (int i = 0; i < Mathf.Min(counts, 96); i++)
        {
            s_smallCursor = (s_smallCursor + 1) % counts;
            TryCull(budget.small[s_smallCursor].r, behind);
        }

        IReadOnlyList<ShelfSlot> slots = ShelfSlot.All;
        int available = 64;
        for (int tick = 0; tick < Mathf.Min(slots.Count, 16) && available > 0; tick++)
        {
            s_stockCursor = (s_stockCursor + 1) % slots.Count;
            ShelfSlot slot = slots[s_stockCursor];
            if (slot == null || !budget.slots.TryGetValue(slot, out HsRenderBudget.SlotState state))
            {
                continue;
            }

            foreach ((Renderer renderer, _) in state.rs)
            {
                TryCull(renderer, behind);
                if (--available == 0)
                {
                    break;
                }
            }
        }
    }

    private static void TryCull(Renderer? renderer, FrustumPlane cameraPlane)
    {
        if (
            renderer == null
            || renderer.shadowCastingMode
                is not (ShadowCastingMode.On or ShadowCastingMode.TwoSided)
            || renderer is not MeshRenderer
        )
        {
            return;
        }

        Bounds bounds = renderer.bounds;
        if (Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)) >= 0.35f)
        {
            return;
        }

        var box = new VisibilityBox(Point(bounds.min), Point(bounds.max));
        if (
            box.Support(cameraPlane) >= -VisibilityGeometry.Margin
            || renderer.GetComponentInParent<CustomerAgent>() != null
            || renderer.GetComponentInParent<StaffAgent>() != null
            || renderer.GetComponentInParent<HsMosaicSphere>() != null
            || renderer.GetComponentInParent<Carryable>() is { IsHeld: true }
        )
        {
            return;
        }

        if (AnyShadowLightReaches(box, 1 << renderer.gameObject.layer))
        {
            return;
        }

        s_hiddenCasters.Add((renderer, renderer.shadowCastingMode));
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static bool AnyShadowLightReaches(VisibilityBox box, int layerMask)
    {
        for (int i = 0; i < s_shadowLights.Count; i++)
        {
            ActiveShadowLight light = s_shadowLights[i];
            if ((light.CullingMask & layerMask) == 0)
            {
                continue;
            }

            bool reaches = light.Type switch
            {
                LightType.Directional => VisibilityGeometry.DirectionalShadowIntersects(
                    s_frustum,
                    box,
                    light.Forward,
                    -0.5f
                ),
                LightType.Point or LightType.Spot => VisibilityGeometry.LocalShadowIntersects(
                    s_frustum,
                    box,
                    light.Position,
                    light.Range
                ),
                _ => true,
            };
            if (reaches)
            {
                return true;
            }
        }

        return false;
    }

    internal static void AddFloors(Vector3 eye, ref int __result)
    {
        Camera? camera = ShopGame.Instance != null ? ShopGame.Instance.cam : null;
        if (
            VisualRenderingModule.PortalCulling?.Value != true
            || !IsWorldCamera(camera)
            || camera == null
        )
        {
            return;
        }

        ReadFrustum(camera);
        Expansion expansion = ShopStage.Owned;
        PortalView view = ShopPortals.Evaluate(
            s_frustum,
            Point(eye),
            (expansion & Expansion.Annex) != Expansion.None,
            (expansion & Expansion.F2) != Expansion.None,
            0.65f
        );
        if (view.Stairs)
        {
            __result |= 3;
        }
    }
}
