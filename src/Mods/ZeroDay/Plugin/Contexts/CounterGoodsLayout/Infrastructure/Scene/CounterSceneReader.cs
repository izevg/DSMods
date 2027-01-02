using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using UnityEngine.SceneManagement;
using static DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterBoundsProjection;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static partial class CounterSceneReader
{
    private const float BodyBevelInsetMeters = 0.012f;

    private const float TabletopExpandMargin = 0.06f;

    private static readonly ConditionalWeakTable<Register, SurfaceCache> Surfaces = new();

    private static readonly ConditionalWeakTable<Transform, RevisionStamp> UnitRevisions = new();

    private static int s_globalUnitRevision;

    private sealed class RevisionStamp
    {
        internal int Value;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct SurfaceInputs(
        Transform Unit,
        Station? Mat,
        Transform? ExternalStand,
        Vector3 Origin,
        Vector3 Right,
        Vector3 Clerk,
        RegisterLayout Layout,
        (float X, float Y) Goods,
        (float X, float Y) Bagging,
        int UnitRevision
    );

    private sealed class SurfaceCache
    {
        internal int SceneHandle;
        internal SurfaceInputs Inputs;
        internal CounterSurface? Surface;
        internal readonly Dictionary<Mesh, FlatTopSample> Meshes = [];
        internal readonly Dictionary<Component, PropProjection> Projections = [];
        internal readonly List<Component> Obsolete = [];
        internal int Observation;
    }

    private sealed class FlatTopSample
    {
        internal List<Vector3> Vertices = [];
        internal List<Vector3> Normals = [];
        internal Matrix4x4 LocalToWorld;
        internal (Vector3 Origin, Vector3 Right, Vector3 Clerk) Basis;
        internal CounterZoneBounds? Bounds;
        internal int Observation;
    }

    private static List<Vector3> s_vertices = [];
    private static List<Vector3> s_normals = [];

    internal static void InvalidateUnit(Transform? unit)
    {
        if (unit != null)
        {
            UnitRevisions.GetOrCreateValue(unit).Value++;
        }
    }

    internal static void InvalidateAllUnits() => s_globalUnitRevision++;

    private static int GetUnitRevision(Transform unit) =>
        s_globalUnitRevision
        + (UnitRevisions.TryGetValue(unit, out RevisionStamp stamp) ? stamp.Value : 0);

    internal static void ClearCache()
    {
        Surfaces.Clear();
        s_globalUnitRevision++;
        s_vertices = [];
        s_normals = [];
        WalkStack.Clear();
        RackStockStack.Clear();
        ColliderScratch.Clear();
        MergedObstacles.Clear();
        ObstacleListScratch.Clear();
    }

    internal static void OnSceneUnloaded(Scene _)
    {
        ClearCache();
        CounterProductGeometry.ClearCache();
    }

    internal static CounterSurface? Read(Register register)
    {
        if (register.mat == null || register.mat.transform.parent == null)
        {
            return null;
        }

        Transform unit = register.mat.transform.parent;
        if (RegisterCounterWidth.HasWidenedUnits)
        {
            RegisterCounterWidth.EnsureBagStandShifted(unit);
        }

        int scene = unit.gameObject.scene.handle;
        if (
            Surfaces.TryGetValue(register, out SurfaceCache surface)
            && surface.SceneHandle != scene
        )
        {
            Surfaces.Remove(register);
        }

        Surfaces.GetOrCreateValue(register).SceneHandle = scene;
        return MeasureUnit(register, unit);
    }

    private static CounterSurface? MeasureUnit(Register register, Transform unit)
    {
        SurfaceInputs inputs = ReadSurfaceInputs(register, unit);
        SurfaceCache cache = Surfaces.GetOrCreateValue(register);
        if (cache.Inputs.UnitRevision != inputs.UnitRevision)
        {
            cache.Meshes.Clear();
            cache.Projections.Clear();
            cache.Surface = null;
        }

        cache.Observation++;
        CounterZoneBounds? support = MeasureTabletopSupport(cache, inputs);
        if (support is not { } bounds)
        {
            cache.Surface = null;
            PruneSceneCache(cache);
            return null;
        }

        CounterZoneBounds expanded = new(
            bounds.MinX - TabletopExpandMargin,
            bounds.MaxX + TabletopExpandMargin,
            bounds.MinY - TabletopExpandMargin,
            bounds.MaxY + TabletopExpandMargin
        );
        CollectUnitObstacles(cache, inputs, unit, expanded);
        PruneSceneCache(cache);
        if (
            inputs.Equals(cache.Inputs)
            && cache.Surface is { } cached
            && bounds == cached.SupportBounds
            && ObstacleListScratch.SequenceEqual(cached.Obstacles)
        )
        {
            return cached;
        }

        cache.Inputs = inputs;
        cache.Surface = new CounterSurface(
            bounds,
            ObstacleListScratch,
            CounterSurface.DefaultLateralClearanceMeters,
            CounterSurface.DefaultVerticalClearanceMeters,
            goodsAnchor: inputs.Goods,
            baggingAnchor: inputs.Bagging,
            useSoftAnchors: true
        );
        return cache.Surface;
    }

    private static void CollectUnitObstacles(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Transform unit,
        CounterZoneBounds expanded
    )
    {
        MergedObstacles.Clear();
        CollectObstaclesRecursive(cache, inputs, unit, expanded, includeRoot: false);
        if (inputs.ExternalStand != null)
        {
            CollectObstaclesRecursive(
                cache,
                inputs,
                inputs.ExternalStand,
                expanded,
                includeRoot: true
            );
        }

        ObstacleListScratch.Clear();
        foreach (KeyValuePair<Transform, CounterPropObstacle> pair in MergedObstacles)
        {
            ObstacleListScratch.Add(pair.Value);
        }
    }

    private static SurfaceInputs ReadSurfaceInputs(Register register, Transform unit)
    {
        Transform? externalStand =
            register.BagStand != null && !register.BagStand.transform.IsChildOf(unit)
                ? register.BagStand.transform
                : null;
        RegisterLayout layout = RegisterLayout.Current ?? RegisterLayout.CounterView;
        return new SurfaceInputs(
            unit,
            register.mat,
            externalStand,
            register.OnCounter(0f, 0f, 0f),
            register.Right,
            register.ToClerk,
            layout,
            (layout.goods.x, layout.goods.y),
            (layout.bagging.x, layout.bagging.y),
            GetUnitRevision(unit)
        );
    }

    private static void PruneSceneCache(SurfaceCache cache)
    {
        List<Component> obsolete = cache.Obsolete;
        foreach (var pair in cache.Projections)
        {
            if (pair.Value.Observation != cache.Observation)
            {
                obsolete.Add(pair.Key);
            }
        }

        foreach (Component component in obsolete)
        {
            cache.Projections.Remove(component);
        }

        obsolete.Clear();
        // Only a few meshes can compete with the tabletop. Clear the retired samples
        // as a group so removed props do not retain meshes for the rest of the scene.
        foreach (FlatTopSample sample in cache.Meshes.Values)
        {
            if (sample.Observation != cache.Observation)
            {
                cache.Meshes.Clear();
                break;
            }
        }
    }

    private static CounterZoneBounds? MeasureTabletopSupport(
        SurfaceCache cache,
        SurfaceInputs inputs
    )
    {
        CounterZoneBounds? support = null;
        float largest = 0f;
        WalkStack.Clear();
        WalkStack.Push(inputs.Unit);
        while (WalkStack.Count > 0)
        {
            Transform candidate = WalkStack.Pop();
            if (!candidate.gameObject.activeInHierarchy || IsExcludedSubtree(candidate))
            {
                continue;
            }

            if (TrySupport(cache, inputs, candidate, largest) is { } top)
            {
                float area = (top.MaxX - top.MinX) * (top.MaxY - top.MinY);
                if (
                    area > largest
                    && top.MinX < 0f
                    && top.MaxX > 0f
                    && top.MinY < 0f
                    && top.MaxY > 0f
                )
                {
                    support = top;
                    largest = area;
                }
            }

            for (int i = 0; i < candidate.childCount; i++)
            {
                WalkStack.Push(candidate.GetChild(i));
            }
        }

        return support;
    }

    private static CounterZoneBounds? TrySupport(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Transform body,
        float largest
    )
    {
        Mesh? mesh = body.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        CounterBox3D outer;
        if (mesh != null)
        {
            Matrix4x4 localToWorld = body.localToWorldMatrix;
            outer = ProjectLocalBounds(
                mesh.bounds,
                localToWorld,
                inputs.Origin,
                inputs.Right,
                inputs.Clerk
            );
            if (
                mesh.isReadable
                && MayContainTabletop(outer, largest)
                && MeasureMeshTop(cache, inputs, mesh, localToWorld) is { } flat
            )
            {
                return InsetBounds(flat, CounterSurface.DefaultEdgeInsetMeters);
            }
        }
        else if (
            !TryMeasureBodyOuterBox(body, inputs.Origin, inputs.Right, inputs.Clerk, out outer)
        )
        {
            return null;
        }

        if (
            outer.MaxUp is >= -0.03f and <= 0.02f
            && outer.MaxX - outer.MinX >= 0.3f
            && outer.MaxY - outer.MinY >= 0.2f
        )
        {
            float inset = BodyBevelInsetMeters + CounterSurface.DefaultEdgeInsetMeters;
            return InsetBounds(new(outer.MinX, outer.MaxX, outer.MinY, outer.MaxY), inset);
        }

        return null;
    }

    private static CounterZoneBounds? MeasureMeshTop(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Mesh mesh,
        Matrix4x4 localToWorld
    )
    {
        if (!cache.Meshes.TryGetValue(mesh, out FlatTopSample sample))
        {
            sample = new FlatTopSample();
            cache.Meshes.Add(mesh, sample);
        }

        var basis = (inputs.Origin, inputs.Right, inputs.Clerk);
        if (
            sample.Observation == cache.Observation
            && basis.Equals(sample.Basis)
            && localToWorld.Equals(sample.LocalToWorld)
        )
        {
            return sample.Bounds;
        }

        bool sameData = RefreshMeshSample(cache, mesh, sample);
        bool sameProjection =
            basis.Equals(sample.Basis) && localToWorld.Equals(sample.LocalToWorld);
        if (sameData && sameProjection)
        {
            return sample.Bounds;
        }

        sample.LocalToWorld = localToWorld;
        sample.Basis = basis;
        sample.Bounds = TryMeasureReadableFlatTop(
            sample.Vertices,
            sample.Normals,
            localToWorld,
            inputs.Origin,
            inputs.Right,
            inputs.Clerk,
            out CounterZoneBounds bounds
        )
            ? bounds
            : null;
        return sample.Bounds;
    }

    private static bool RefreshMeshSample(SurfaceCache cache, Mesh mesh, FlatTopSample sample)
    {
        if (sample.Observation == cache.Observation)
        {
            return true;
        }

        // Readable Unity meshes expose no general edit counter. Check complete
        // untracked mesh data once per observation without allocating arrays.
        mesh.GetVertices(s_vertices);
        mesh.GetNormals(s_normals);
        sample.Observation = cache.Observation;
        if (SameVectors(s_vertices, sample.Vertices) && SameVectors(s_normals, sample.Normals))
        {
            return true;
        }

        (sample.Vertices, s_vertices) = (s_vertices, sample.Vertices);
        (sample.Normals, s_normals) = (s_normals, sample.Normals);
        return false;
    }

    private static bool SameVectors(List<Vector3> current, List<Vector3> previous)
    {
        if (current.Count != previous.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            if (!current[i].Equals(previous[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MayContainTabletop(CounterBox3D outer, float largest)
    {
        // A winning top spans the register origin and fits inside its projected mesh bounds.
        // Include slack for the separate vertex projection at the edges.
        const float pad = 0.0001f;
        float width = outer.MaxX - outer.MinX + 2f * pad;
        float depth = outer.MaxY - outer.MinY + 2f * pad;
        return outer.MinX <= pad
            && outer.MaxX >= -pad
            && outer.MinY <= pad
            && outer.MaxY >= -pad
            && outer.MinUp <= 0.02f + pad
            && outer.MaxUp >= -0.03f - pad
            && width >= 0.3f
            && depth >= 0.2f
            && width * depth > largest;
    }

    private static bool TryMeasureReadableFlatTop(
        List<Vector3> vertices,
        List<Vector3> normals,
        Matrix4x4 localToWorld,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        out CounterZoneBounds bounds
    )
    {
        bounds = default;
        if (vertices.Count == 0 || normals.Count != vertices.Count)
        {
            return false;
        }

        float topH = FindFlatTopHeight(vertices, normals, localToWorld, origin);
        return !float.IsNegativeInfinity(topH)
            && TryAccumulateFlatTopBounds(
                vertices,
                normals,
                localToWorld,
                origin,
                right,
                clerk,
                topH,
                out bounds
            );
    }

    private static bool TryAccumulateFlatTopBounds(
        List<Vector3> vertices,
        List<Vector3> normals,
        Matrix4x4 ltw,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        float topH,
        out CounterZoneBounds bounds
    )
    {
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        var heightAxis = new Vector3(ltw.m10, ltw.m11, ltw.m12);
        int count = 0;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 vertex = vertices[i];
            float h = Vector3.Dot(heightAxis, vertex) + ltw.m13 - origin.y;
            if (Mathf.Abs(h - topH) > 0.005f || ltw.MultiplyVector(normals[i]).normalized.y < 0.95f)
            {
                continue;
            }

            Vector3 delta = ltw.MultiplyPoint3x4(vertex) - origin;
            float x = Vector3.Dot(delta, right);
            float y = Vector3.Dot(delta, clerk);
            if (x < minX)
                minX = x;
            if (x > maxX)
                maxX = x;
            if (y < minY)
                minY = y;
            if (y > maxY)
                maxY = y;
            count++;
        }

        bounds = new CounterZoneBounds(minX, maxX, minY, maxY);
        return count >= 4 && maxX - minX >= 0.3f && maxY - minY >= 0.2f;
    }

    private static float FindFlatTopHeight(
        List<Vector3> vertices,
        List<Vector3> normals,
        Matrix4x4 ltw,
        Vector3 origin
    )
    {
        var heightAxis = new Vector3(ltw.m10, ltw.m11, ltw.m12);
        float bestH = float.NegativeInfinity;
        for (int i = 0; i < vertices.Count; i++)
        {
            float h = Vector3.Dot(heightAxis, vertices[i]) + ltw.m13 - origin.y;
            if (
                h is >= -0.03f and <= 0.02f
                && h > bestH
                && !(ltw.MultiplyVector(normals[i]).normalized.y < 0.95f)
            )
            {
                bestH = h;
            }
        }

        return bestH;
    }

    private static bool TryMeasureBodyOuterBox(
        Transform body,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        out CounterBox3D box
    )
    {
        if (body.TryGetComponent(out Renderer renderer) && renderer.enabled)
        {
            box = ProjectLocalBounds(
                renderer.localBounds,
                body.localToWorldMatrix,
                origin,
                right,
                clerk
            );
            return true;
        }

        if (body.TryGetComponent(out Collider collider) && collider.enabled && !collider.isTrigger)
        {
            box = ProjectColliderBounds(collider, origin, right, clerk);
            return true;
        }

        box = default;
        return false;
    }

    private static bool IsBodyName(string name) =>
        name.EndsWith("_Body", StringComparison.Ordinal)
        || string.Equals(name, "Body", StringComparison.Ordinal);

    private static CounterZoneBounds InsetBounds(CounterZoneBounds bounds, float inset)
    {
        float minX = bounds.MinX + inset;
        float maxX = bounds.MaxX - inset;
        float minY = bounds.MinY + inset;
        float maxY = bounds.MaxY - inset;
        return minX < maxX && minY < maxY ? new CounterZoneBounds(minX, maxX, minY, maxY) : bounds;
    }
}
