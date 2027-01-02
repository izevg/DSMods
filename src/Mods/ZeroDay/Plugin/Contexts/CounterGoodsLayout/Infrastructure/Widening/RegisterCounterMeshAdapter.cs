using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout.Slicing;
using UnityEngine;
using UnityEngine.Rendering;
using NumVec3 = System.Numerics.Vector3;
using NumVec4 = System.Numerics.Vector4;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class RegisterCounterMeshAdapter
{
    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct CacheKey(Mesh Source, int AxisIndex, int RightAxisSign);

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct MeshLease(
        CacheKey Key,
        Mesh WidenedMesh,
        (float Min, float Max) TabletopAxisSpan
    );

    private sealed class CachedMesh(Mesh widened, (float Min, float Max) tabletopAxisSpan)
    {
        internal Mesh Widened { get; } = widened;
        internal (float Min, float Max) TabletopAxisSpan { get; } = tabletopAxisSpan;
        internal int RefCount { get; set; }
    }

    private static readonly Dictionary<CacheKey, CachedMesh> Cache = [];
    private static readonly List<Vector3> ScratchVec3 = [];
    private static readonly List<Vector4> ScratchVec4 = [];
    private static readonly List<Color> ScratchColors = [];
    private static readonly List<int> ScratchTriangles = [];

    internal static bool TryAcquireWidenedMesh(
        Transform body,
        int axisIndex,
        int rightAxisSign,
        out MeshFilter? filter,
        out MeshCollider? collider,
        out Mesh? originalFilterMesh,
        out Mesh? originalColliderMesh,
        out MeshLease lease
    )
    {
        originalColliderMesh = null;
        lease = default;

        if (!ValidateBodyComponents(body, out filter, out collider, out originalFilterMesh))
        {
            return false;
        }

        originalColliderMesh = collider != null ? collider.sharedMesh : null;
        var key = new CacheKey(originalFilterMesh!, axisIndex, rightAxisSign);
        if (TryReuseCached(key, out lease))
        {
            return true;
        }

        MeshSliceData? sourceData = TryReadMeshData(originalFilterMesh!);
        if (
            sourceData is null
            || !RegisterTabletopProfile.TryStretchTabletop(
                sourceData,
                axisIndex,
                rightAxisSign,
                out MeshSliceData? stretched,
                out _
            )
            || stretched is null
        )
        {
            return false;
        }

        Mesh widened = UploadMesh(stretched, originalFilterMesh!.name);
        (float minAxis, float maxAxis) = RegisterTabletopProfile.ComputeSubmeshAxisSpan(
            stretched,
            RegisterTabletopProfile.TabletopSubmeshIndex,
            axisIndex
        );
        var entry = new CachedMesh(widened, (minAxis, maxAxis)) { RefCount = 1 };
        Cache[key] = entry;
        lease = new MeshLease(key, widened, entry.TabletopAxisSpan);
        return true;
    }

    internal static void Release(CacheKey key, bool deferRetire)
    {
        if (!Cache.TryGetValue(key, out CachedMesh entry))
        {
            return;
        }

        entry.RefCount = Math.Max(0, entry.RefCount - 1);
        if (!deferRetire && entry.RefCount == 0)
        {
            Cache.Remove(key);
            RetireMesh(entry.Widened);
        }
    }

    internal static void PruneUnused()
    {
        List<CacheKey>? dead = null;
        foreach (KeyValuePair<CacheKey, CachedMesh> pair in Cache)
        {
            if (pair.Value.RefCount <= 0 || !UnityObjectGuard.IsLive(pair.Value.Widened))
            {
                dead ??= [];
                dead.Add(pair.Key);
            }
        }

        if (dead is null)
        {
            return;
        }

        for (int i = 0; i < dead.Count; i++)
        {
            CacheKey key = dead[i];
            if (Cache.Remove(key, out CachedMesh entry))
            {
                RetireMesh(entry.Widened);
            }
        }
    }

    internal static void ClearAll()
    {
        foreach (CachedMesh entry in Cache.Values)
        {
            RetireMesh(entry.Widened);
        }

        Cache.Clear();
    }

    private static bool ValidateBodyComponents(
        Transform body,
        out MeshFilter? filter,
        out MeshCollider? collider,
        out Mesh? sourceMesh
    )
    {
        collider = null;
        sourceMesh = null;

        if (!body.TryGetComponent(out filter) || filter == null)
        {
            return false;
        }

        sourceMesh = filter.sharedMesh;
        if (sourceMesh == null || !sourceMesh.isReadable)
        {
            return false;
        }

        if (body.TryGetComponent(out MeshRenderer renderer) && renderer.isPartOfStaticBatch)
        {
            return false;
        }

        if (body.TryGetComponent(out collider) && collider != null)
        {
            Mesh? colliderMesh = collider.sharedMesh;
            if (colliderMesh != null && !ReferenceEquals(colliderMesh, sourceMesh))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReuseCached(CacheKey key, out MeshLease lease)
    {
        if (Cache.TryGetValue(key, out CachedMesh cached))
        {
            if (UnityObjectGuard.IsLive(cached.Widened))
            {
                cached.RefCount++;
                lease = new MeshLease(key, cached.Widened, cached.TabletopAxisSpan);
                return true;
            }

            Cache.Remove(key);
        }

        lease = default;
        return false;
    }

    private static MeshSliceData? TryReadMeshData(Mesh mesh)
    {
        int subMeshCount = mesh.subMeshCount;
        if (subMeshCount != RegisterTabletopProfile.ExpectedSubmeshCount)
        {
            return null;
        }

        ScratchVec3.Clear();
        mesh.GetVertices(ScratchVec3);
        int vertexCount = ScratchVec3.Count;
        if (vertexCount == 0)
        {
            return null;
        }

        NumVec3[] positions = ToNumericsVec3(ScratchVec3);
        NumVec3[]? normals = ReadOptionalVec3(mesh, vertexCount);
        NumVec4[]? tangents = ReadOptionalTangents(mesh, vertexCount);
        NumVec4[]? colors = ReadOptionalColors(mesh, vertexCount);
        MeshUvChannel[] uvs = ReadUvChannels(mesh, vertexCount);
        int[][] submeshes = ReadSubmeshes(mesh, subMeshCount);

        return new MeshSliceData(positions, normals, tangents, colors, uvs, submeshes);
    }

    private static NumVec3[]? ReadOptionalVec3(Mesh mesh, int vertexCount)
    {
        ScratchVec3.Clear();
        mesh.GetNormals(ScratchVec3);
        return ScratchVec3.Count == vertexCount ? ToNumericsVec3(ScratchVec3) : null;
    }

    private static NumVec4[]? ReadOptionalTangents(Mesh mesh, int vertexCount)
    {
        ScratchVec4.Clear();
        mesh.GetTangents(ScratchVec4);
        return ScratchVec4.Count == vertexCount ? ToNumericsVec4(ScratchVec4) : null;
    }

    private static NumVec4[]? ReadOptionalColors(Mesh mesh, int vertexCount)
    {
        ScratchColors.Clear();
        mesh.GetColors(ScratchColors);
        if (ScratchColors.Count != vertexCount)
        {
            return null;
        }

        var result = new NumVec4[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            Color c = ScratchColors[i];
            result[i] = new NumVec4(c.r, c.g, c.b, c.a);
        }

        return result;
    }

    private static MeshUvChannel[] ReadUvChannels(Mesh mesh, int vertexCount)
    {
        var channels = new List<MeshUvChannel>(2);
        for (int c = 0; c < 8; c++)
        {
            ScratchVec4.Clear();
            mesh.GetUVs(c, ScratchVec4);
            if (ScratchVec4.Count != vertexCount)
            {
                continue;
            }

            int dimension = InferUvDimension(ScratchVec4);
            channels.Add(new MeshUvChannel(c, dimension, ToNumericsVec4(ScratchVec4)));
        }

        return channels.ToArray();
    }

    private static int InferUvDimension(List<Vector4> values)
    {
        bool hasZ = false;
        for (int i = 0; i < values.Count; i++)
        {
            Vector4 v = values[i];
            if (v.w != 0f)
            {
                return 4;
            }

            if (v.z != 0f)
            {
                hasZ = true;
            }
        }

        return hasZ ? 3 : 2;
    }

    private static int[][] ReadSubmeshes(Mesh mesh, int subMeshCount)
    {
        int[][] submeshes = new int[subMeshCount][];
        for (int s = 0; s < subMeshCount; s++)
        {
            ScratchTriangles.Clear();
            mesh.GetTriangles(ScratchTriangles, s);
            submeshes[s] = ScratchTriangles.ToArray();
        }

        return submeshes;
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Retire the staged mesh if any native upload call fails."
    )]
    private static Mesh UploadMesh(MeshSliceData data, string sourceName)
    {
        var mesh = new Mesh
        {
            name = string.IsNullOrEmpty(sourceName)
                ? "FX_RegisterCounter_Body_Widened"
                : $"{sourceName}_Widened",
            hideFlags = HideFlags.DontSave,
        };
        try
        {
            PopulateMesh(mesh, data);
            return mesh;
        }
        catch (Exception primary)
        {
            try
            {
                RetireMesh(mesh);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    private static void PopulateMesh(Mesh mesh, MeshSliceData data)
    {
        mesh.indexFormat =
            data.VertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(ToUnityVec3(data.Positions));
        if (data.HasNormals)
        {
            mesh.SetNormals(ToUnityVec3(data.Normals));
        }

        if (data.HasTangents)
        {
            mesh.SetTangents(ToUnityVec4(data.Tangents));
        }

        if (data.HasColors)
        {
            mesh.SetColors(ToUnityColors(data.Colors));
        }

        for (int c = 0; c < data.UvChannels.Count; c++)
        {
            UploadUvChannel(mesh, data.UvChannels[c]);
        }

        mesh.subMeshCount = data.SubmeshCount;
        for (int s = 0; s < data.SubmeshCount; s++)
        {
            mesh.SetTriangles(data.SubmeshTriangles(s).ToArray(), s, calculateBounds: false);
        }

        (NumVec3 min, NumVec3 max) = data.Bounds;
        var size = new Vector3(max.X - min.X, max.Y - min.Y, max.Z - min.Z);
        var center = new Vector3(min.X, min.Y, min.Z) + size * 0.5f;
        mesh.bounds = new Bounds(center, size);
    }

    private static void UploadUvChannel(Mesh mesh, MeshUvChannel channel)
    {
        ReadOnlySpan<NumVec4> values = channel.Values;
        if (channel.Dimension == 2)
        {
            var uvs = new Vector2[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                uvs[i] = new Vector2(values[i].X, values[i].Y);
            }

            mesh.SetUVs(channel.Channel, uvs);
        }
        else if (channel.Dimension == 3)
        {
            var uvs = new Vector3[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                uvs[i] = new Vector3(values[i].X, values[i].Y, values[i].Z);
            }

            mesh.SetUVs(channel.Channel, uvs);
        }
        else
        {
            mesh.SetUVs(channel.Channel, ToUnityVec4(values));
        }
    }

    private static void RetireMesh(Mesh mesh)
    {
        if (UnityObjectGuard.IsLive(mesh))
        {
            GameResourceRetirement.Instance.Retire(mesh);
        }
    }

    private static NumVec3[] ToNumericsVec3(List<Vector3> source)
    {
        var result = new NumVec3[source.Count];
        for (int i = 0; i < source.Count; i++)
        {
            Vector3 v = source[i];
            result[i] = new NumVec3(v.x, v.y, v.z);
        }

        return result;
    }

    private static NumVec4[] ToNumericsVec4(List<Vector4> source)
    {
        var result = new NumVec4[source.Count];
        for (int i = 0; i < source.Count; i++)
        {
            Vector4 v = source[i];
            result[i] = new NumVec4(v.x, v.y, v.z, v.w);
        }

        return result;
    }

    private static Vector3[] ToUnityVec3(ReadOnlySpan<NumVec3> source)
    {
        var result = new Vector3[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            NumVec3 v = source[i];
            result[i] = new Vector3(v.X, v.Y, v.Z);
        }

        return result;
    }

    private static Vector4[] ToUnityVec4(ReadOnlySpan<NumVec4> source)
    {
        var result = new Vector4[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            NumVec4 v = source[i];
            result[i] = new Vector4(v.X, v.Y, v.Z, v.W);
        }

        return result;
    }

    private static Color[] ToUnityColors(ReadOnlySpan<NumVec4> source)
    {
        var result = new Color[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            NumVec4 c = source[i];
            result[i] = new Color(c.X, c.Y, c.Z, c.W);
        }

        return result;
    }
}
