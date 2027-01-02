using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.TestKit.Unity;
using Hshop;
using Mono.Cecil;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal sealed partial class CounterRuntimeHarness
{
    internal sealed class StubMeshData
    {
        internal string Name { get; set; } = "Mesh";
        internal HideFlags HideFlags { get; set; }
        internal IndexFormat IndexFormat { get; set; }
        internal bool IsReadable { get; set; } = true;
        internal Vector3[] Vertices { get; set; } = [];
        internal Vector3[] Normals { get; set; } = [];
        internal Vector4[] Tangents { get; set; } = [];
        internal Color[] Colors { get; set; } = [];
        internal Dictionary<int, Vector4[]> Uvs { get; } = [];
        internal int SubMeshCount { get; set; }
        internal Dictionary<int, int[]> Triangles { get; } = [];
        internal Bounds Bounds { get; set; }
    }

    private readonly Dictionary<Mesh, StubMeshData> _meshes = [];
    private readonly Dictionary<MeshFilter, Mesh?> _filterMeshes = [];
    private readonly Dictionary<MeshCollider, Mesh?> _colliderMeshes = [];
    private readonly HashSet<Renderer> _staticBatchedRenderers = [];
    private readonly Dictionary<GameObject, Scene> _scenes = [];

    internal int SyncTransformsCount { get; private set; }
    internal List<ShelfSlot> DirtyShelfSlots { get; } = [];
    internal List<UnityEngine.Object> RetiredResources { get; } = [];
    internal Action? OnReadRendererBounds { get; set; }

    internal Mesh RegisterMesh(StubMeshData data)
    {
        Mesh mesh = FakeUnityObject.CreateLive<Mesh>();
        _meshes[mesh] = data;
        return mesh;
    }

    internal StubMeshData GetMeshData(Mesh mesh) => _meshes[mesh];

    internal void SetFilterMesh(MeshFilter filter, Mesh? mesh) => _filterMeshes[filter] = mesh;

    internal Mesh? GetFilterMesh(MeshFilter filter) => _filterMeshes.GetValueOrDefault(filter);

    internal void SetColliderMesh(MeshCollider collider, Mesh? mesh) =>
        _colliderMeshes[collider] = mesh;

    internal Mesh? GetColliderMesh(MeshCollider collider) =>
        _colliderMeshes.GetValueOrDefault(collider);

    internal void SetStaticBatched(Renderer renderer, bool batched)
    {
        if (batched)
        {
            _staticBatchedRenderers.Add(renderer);
        }
        else
        {
            _staticBatchedRenderers.Remove(renderer);
        }
    }

    internal void SetScene(GameObject go, int handle) => _scenes[go] = CreateSceneHandle(handle);

    internal static Scene CreateSceneHandle(int handle) =>
        (Scene)CreateWrappedHandle(typeof(Scene), handle);

    private static object CreateWrappedHandle(Type type, int handle)
    {
        if (type == typeof(int))
        {
            return handle;
        }

        object boxed = Activator.CreateInstance(type)!;
        FieldInfo inner = type.GetFields(
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
        )[0];
        inner.SetValue(boxed, CreateWrappedHandle(inner.FieldType, handle));
        return boxed;
    }

    private static MethodInfo? ResolveWideningStub(
        MethodReference target,
        string typeName,
        string name
    )
    {
        if (
            string.Equals(typeName, "UnityEngine.Mesh", StringComparison.Ordinal)
            && string.Equals(name, nameof(Mesh.SetUVs), StringComparison.Ordinal)
            && target.Parameters.Count == 2
        )
        {
            return target.Parameters[1].ParameterType.FullName switch
            {
                "UnityEngine.Vector2[]" => Stub(nameof(StubMeshSetUvs2)),
                "UnityEngine.Vector3[]" => Stub(nameof(StubMeshSetUvs3)),
                "UnityEngine.Vector4[]" => Stub(nameof(StubMeshSetUvs4)),
                _ => null,
            };
        }

        if (
            typeName.StartsWith(
                "DojinshiShop.ModsBase.Domain.Resources.IResourceRetirement`1",
                StringComparison.Ordinal
            )
            && string.Equals(
                name,
                nameof(IResourceRetirement<UnityEngine.Object>.Retire),
                StringComparison.Ordinal
            )
        )
        {
            return Stub(nameof(StubRetireResource));
        }

        return (typeName, name, target.Parameters.Count) switch
        {
            ("UnityEngine.Mesh", ".ctor", 0) => Stub(nameof(StubNewMesh)),
            ("UnityEngine.Mesh", "get_isReadable", 0) => Stub(nameof(StubMeshIsReadable)),
            ("UnityEngine.Mesh", "get_subMeshCount", 0) => Stub(nameof(StubMeshGetSubMeshCount)),
            ("UnityEngine.Mesh", "set_subMeshCount", 1) => Stub(nameof(StubMeshSetSubMeshCount)),
            ("UnityEngine.Mesh", "get_bounds", 0) => Stub(nameof(StubMeshGetBounds)),
            ("UnityEngine.Mesh", "set_bounds", 1) => Stub(nameof(StubMeshSetBounds)),
            ("UnityEngine.Mesh", "set_indexFormat", 1) => Stub(nameof(StubMeshSetIndexFormat)),
            ("UnityEngine.Mesh", nameof(Mesh.GetVertices), 1) => Stub(nameof(StubMeshGetVertices)),
            ("UnityEngine.Mesh", nameof(Mesh.GetNormals), 1) => Stub(nameof(StubMeshGetNormals)),
            ("UnityEngine.Mesh", nameof(Mesh.GetTangents), 1) => Stub(nameof(StubMeshGetTangents)),
            ("UnityEngine.Mesh", nameof(Mesh.GetColors), 1) => Stub(nameof(StubMeshGetColors)),
            ("UnityEngine.Mesh", nameof(Mesh.GetUVs), 2) => Stub(nameof(StubMeshGetUvs)),
            ("UnityEngine.Mesh", nameof(Mesh.GetTriangles), 2) => Stub(
                nameof(StubMeshGetTriangles)
            ),
            ("UnityEngine.Mesh", nameof(Mesh.SetVertices), 1) => Stub(nameof(StubMeshSetVertices)),
            ("UnityEngine.Mesh", nameof(Mesh.SetNormals), 1) => Stub(nameof(StubMeshSetNormals)),
            ("UnityEngine.Mesh", nameof(Mesh.SetTangents), 1) => Stub(nameof(StubMeshSetTangents)),
            ("UnityEngine.Mesh", nameof(Mesh.SetColors), 1) => Stub(nameof(StubMeshSetColors)),
            ("UnityEngine.Mesh", nameof(Mesh.SetTriangles), 3) => Stub(
                nameof(StubMeshSetTriangles)
            ),
            ("UnityEngine.MeshFilter", "get_sharedMesh", 0) => Stub(
                nameof(StubFilterGetSharedMesh)
            ),
            ("UnityEngine.MeshFilter", "set_sharedMesh", 1) => Stub(
                nameof(StubFilterSetSharedMesh)
            ),
            ("UnityEngine.MeshCollider", "get_sharedMesh", 0) => Stub(
                nameof(StubColliderGetSharedMesh)
            ),
            ("UnityEngine.MeshCollider", "set_sharedMesh", 1) => Stub(
                nameof(StubColliderSetSharedMesh)
            ),
            ("UnityEngine.Renderer", "get_isPartOfStaticBatch", 0) => Stub(
                nameof(StubRendererStaticBatch)
            ),
            ("UnityEngine.Object", "set_name", 1) => Stub(nameof(StubObjectSetName)),
            ("UnityEngine.Object", "set_hideFlags", 1) => Stub(nameof(StubObjectSetHideFlags)),
            ("UnityEngine.GameObject", "get_scene", 0) => Stub(nameof(StubGameObjectScene)),
            ("Hshop.StockBatcher", nameof(StockBatcher.Dirty), 1) => Stub(
                nameof(StubStockBatcherDirty)
            ),
            _ => null,
        };
    }

    private static Mesh StubNewMesh() => Current.RegisterMesh(new StubMeshData());

    private static bool StubMeshIsReadable(Mesh mesh) =>
        Current._meshes.TryGetValue(mesh, out StubMeshData? data) && data.IsReadable;

    private static int StubMeshGetSubMeshCount(Mesh mesh) => Current._meshes[mesh].SubMeshCount;

    private static void StubMeshSetSubMeshCount(Mesh mesh, int count) =>
        Current._meshes[mesh].SubMeshCount = count;

    private static Bounds StubMeshGetBounds(Mesh mesh) => Current._meshes[mesh].Bounds;

    private static void StubMeshSetBounds(Mesh mesh, Bounds bounds) =>
        Current._meshes[mesh].Bounds = bounds;

    private static void StubMeshSetIndexFormat(Mesh mesh, IndexFormat format) =>
        Current._meshes[mesh].IndexFormat = format;

    private static void StubMeshGetVertices(Mesh mesh, List<Vector3> target)
    {
        target.Clear();
        target.AddRange(Current._meshes[mesh].Vertices);
    }

    private static void StubMeshGetNormals(Mesh mesh, List<Vector3> target)
    {
        target.Clear();
        target.AddRange(Current._meshes[mesh].Normals);
    }

    private static void StubMeshGetTangents(Mesh mesh, List<Vector4> target)
    {
        target.Clear();
        target.AddRange(Current._meshes[mesh].Tangents);
    }

    private static void StubMeshGetColors(Mesh mesh, List<Color> target)
    {
        target.Clear();
        target.AddRange(Current._meshes[mesh].Colors);
    }

    private static void StubMeshGetUvs(Mesh mesh, int channel, List<Vector4> target)
    {
        target.Clear();
        if (Current._meshes[mesh].Uvs.TryGetValue(channel, out Vector4[]? values))
        {
            target.AddRange(values);
        }
    }

    private static void StubMeshGetTriangles(Mesh mesh, List<int> target, int submesh)
    {
        target.Clear();
        if (Current._meshes[mesh].Triangles.TryGetValue(submesh, out int[]? indices))
        {
            target.AddRange(indices);
        }
    }

    private static void StubMeshSetVertices(Mesh mesh, Vector3[] values) =>
        Current._meshes[mesh].Vertices = values;

    private static void StubMeshSetNormals(Mesh mesh, Vector3[] values) =>
        Current._meshes[mesh].Normals = values;

    private static void StubMeshSetTangents(Mesh mesh, Vector4[] values) =>
        Current._meshes[mesh].Tangents = values;

    private static void StubMeshSetColors(Mesh mesh, Color[] values) =>
        Current._meshes[mesh].Colors = values;

    private static void StubMeshSetUvs2(Mesh mesh, int channel, Vector2[] values)
    {
        var copy = new Vector4[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            copy[i] = new Vector4(values[i].x, values[i].y, 0f, 0f);
        }

        Current._meshes[mesh].Uvs[channel] = copy;
    }

    private static void StubMeshSetUvs3(Mesh mesh, int channel, Vector3[] values)
    {
        var copy = new Vector4[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            copy[i] = new Vector4(values[i].x, values[i].y, values[i].z, 0f);
        }

        Current._meshes[mesh].Uvs[channel] = copy;
    }

    private static void StubMeshSetUvs4(Mesh mesh, int channel, Vector4[] values) =>
        Current._meshes[mesh].Uvs[channel] = values;

    private static void StubMeshSetTriangles(Mesh mesh, int[] values, int submesh, bool _) =>
        Current._meshes[mesh].Triangles[submesh] = values;

    private static Mesh? StubFilterGetSharedMesh(MeshFilter filter) =>
        Current.GetFilterMesh(filter);

    private static void StubFilterSetSharedMesh(MeshFilter filter, Mesh? mesh) =>
        Current.SetFilterMesh(filter, mesh);

    private static Mesh? StubColliderGetSharedMesh(MeshCollider collider) =>
        Current.GetColliderMesh(collider);

    private static void StubColliderSetSharedMesh(MeshCollider collider, Mesh? mesh) =>
        Current.SetColliderMesh(collider, mesh);

    private static bool StubRendererStaticBatch(Renderer renderer) =>
        Current._staticBatchedRenderers.Contains(renderer);

    private static Bounds StubWideningRendererBounds(Renderer renderer)
    {
        Current.OnReadRendererBounds?.Invoke();
        return StubRendererBounds(renderer);
    }

    private static string StubObjectGetName(UnityEngine.Object target) =>
        target is Mesh mesh && Current._meshes.TryGetValue(mesh, out StubMeshData? data)
            ? data.Name
            : StubName(target);

    private static void StubObjectSetName(UnityEngine.Object target, string name)
    {
        if (target is Mesh mesh && Current._meshes.TryGetValue(mesh, out StubMeshData? data))
        {
            data.Name = name;
        }
    }

    private static void StubObjectSetHideFlags(UnityEngine.Object target, HideFlags flags)
    {
        if (target is Mesh mesh && Current._meshes.TryGetValue(mesh, out StubMeshData? data))
        {
            data.HideFlags = flags;
        }
    }

    private static Scene StubGameObjectScene(GameObject go) =>
        Current._scenes.GetValueOrDefault(go);

    private static void StubStockBatcherDirty(ShelfSlot slot) => Current.DirtyShelfSlots.Add(slot);

    private static void StubRetireResource(object _, UnityEngine.Object resource)
    {
        Current.RetiredResources.Add(resource);
        FakeUnityObject.MarkDestroyed(resource);
    }
}
