using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Hshop;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class StockBatchRevision
{
    [ThreadStatic]
    private static Scratch? s_scratch;

    private const int MaxVertices = 16384;
    private const int MaxRenderers = 32;
    private static readonly ConditionalWeakTable<Shader, MaterialSchema> Schemas = new();

    private sealed class MaterialSchema(Shader shader)
    {
        internal (int Id, ShaderPropertyType Type)[] Properties { get; } =
            Enumerable
                .Range(0, shader.GetPropertyCount())
                .Select(index => (shader.GetPropertyNameId(index), shader.GetPropertyType(index)))
                .ToArray();
        internal LocalKeyword[] Keywords { get; } = shader.keywordSpace.keywords;
    }

    private sealed class MeshIdentity : IEqualityComparer<Mesh>
    {
        internal static readonly MeshIdentity Instance = new();

        public bool Equals(Mesh? x, Mesh? y) => ReferenceEquals(x, y);

        public int GetHashCode(Mesh obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class Scratch
    {
        internal readonly List<Renderer> Renderers = new(MaxRenderers);
        internal readonly List<Material> Materials = new(8);
        internal readonly List<Vector3> Vertices = new();
        internal readonly List<Vector4> Attributes = new();
        internal readonly List<Color32> Colors = new();
        internal readonly List<int> Indices = new();
        internal readonly Dictionary<Mesh, int> MeshHashes = new(MeshIdentity.Instance);
    }

    internal static int? Read(StockBatcher.Batch batch)
    {
        if (
            !batch.built
            || batch.ineligible != 0
            || batch.root == null
            || batch.slot == null
            || batch.members.Count == 0
            || batch.parts.Count == 0
            || batch.byProduct.Count != batch.members.Count
            || batch.root.activeSelf != batch.merged
        )
        {
            return null;
        }

        var hash = new HashCode();
        AddIdentity(ref hash, batch.slot);
        AddIdentity(ref hash, batch.root);
        hash.Add(batch.slot.width);
        hash.Add(batch.slot.transform.localToWorldMatrix);
        Scratch scratch = s_scratch ?? new Scratch();
        s_scratch = null;
        try
        {
            return HashMembers(batch, scratch, ref hash) && HashParts(batch, scratch, ref hash)
                ? hash.ToHashCode()
                : null;
        }
        finally
        {
            scratch.Renderers.Clear();
            scratch.Materials.Clear();
            scratch.MeshHashes.Clear();
            if (
                scratch.Renderers.Capacity <= MaxRenderers
                && scratch.Materials.Capacity <= MaxRenderers
            )
            {
                s_scratch = scratch;
            }
        }
    }

    private static bool HashMembers(StockBatcher.Batch batch, Scratch scratch, ref HashCode hash)
    {
        foreach (StockBatcher.Member member in batch.members)
        {
            if (
                member.p == null
                || member.t == null
                || member.lod == null
                || !ReferenceEquals(member.p.transform, member.t)
                || !ReferenceEquals(member.t.parent, batch.slot.transform)
                || !member.p.gameObject.activeInHierarchy
                || !member.p.enabled
                || member.hidden != batch.merged
                || !batch.byProduct.TryGetValue(member.p, out StockBatcher.Member found)
                || !ReferenceEquals(found, member)
                || !HashRenderers(member, scratch, ref hash)
            )
            {
                return false;
            }

            AddIdentity(ref hash, member);
            AddIdentity(ref hash, member.p.data);
            hash.Add(member.t.localToWorldMatrix);
            hash.Add(member.behind);
        }

        return true;
    }

    private static bool HashRenderers(
        StockBatcher.Member member,
        Scratch scratch,
        ref HashCode hash
    )
    {
        List<Renderer> current = scratch.Renderers;
        member.p.GetComponentsInChildren(includeInactive: true, current);
        if (
            member.rs is null
            || member.was is null
            || member.was.Length != current.Count
            || member.rs.Length != current.Count
            || current.Count is 0 or > MaxRenderers
            || member.lod.enabled != (!member.hidden && member.lodWas)
        )
        {
            return false;
        }

        AddIdentity(ref hash, member.lod);
        hash.Add(member.lodWas);
        LOD[] lods = member.lod.GetLODs();
        foreach (LOD lod in lods)
        {
            hash.Add(lod.screenRelativeTransitionHeight);
            foreach (Renderer renderer in lod.renderers ?? [])
            {
                AddIdentity(ref hash, renderer);
            }
        }

        for (int index = 0; index < current.Count; index++)
        {
            Renderer renderer = current[index];
            if (
                renderer is not MeshRenderer
                || renderer == null
                || !ReferenceEquals(renderer, member.rs[index])
                || renderer.enabled != (!member.hidden && member.was[index])
                || renderer.forceRenderingOff
                || renderer.HasPropertyBlock()
                || !renderer.TryGetComponent<MeshFilter>(out var filter)
                || filter.sharedMesh == null
            )
            {
                return false;
            }

            AddIdentity(ref hash, renderer);
            hash.Add(member.was[index]);
            hash.Add(renderer.localToWorldMatrix);
            hash.Add(renderer.gameObject.activeSelf);
            if (
                !HashMesh(filter.sharedMesh, scratch, ref hash)
                || !HashMaterials(renderer, scratch, ref hash)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool HashParts(StockBatcher.Batch batch, Scratch scratch, ref HashCode hash)
    {
        foreach (StockBatcher.Part part in batch.parts)
        {
            if (
                part.r == null
                || part.filter == null
                || part.mesh == null
                || !part.r.transform.IsChildOf(batch.root.transform)
                || !ReferenceEquals(part.filter.sharedMesh, part.mesh)
            )
            {
                return false;
            }

            AddIdentity(ref hash, part.r);
            hash.Add(part.r.enabled);
            hash.Add(part.r.gameObject.activeSelf);
            hash.Add(part.r.forceRenderingOff);
            if (
                part.r.HasPropertyBlock()
                || !HashMesh(part.mesh, scratch, ref hash)
                || !HashMaterials(part.r, scratch, ref hash)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool HashMesh(Mesh mesh, Scratch scratch, ref HashCode hash)
    {
        if (!scratch.MeshHashes.TryGetValue(mesh, out int signature))
        {
            var content = new HashCode();
            if (!HashMeshContent(mesh, scratch, ref content))
            {
                return false;
            }

            signature = content.ToHashCode();
            scratch.MeshHashes.Add(mesh, signature);
        }

        AddIdentity(ref hash, mesh);
        hash.Add(signature);
        return true;
    }

    private static bool HashMeshContent(Mesh mesh, Scratch scratch, ref HashCode hash)
    {
        if (
            !mesh.isReadable
            || mesh.vertexCount is 0 or > MaxVertices
            || mesh.subMeshCount is 0 or > 8
        )
        {
            return false;
        }

        hash.Add(mesh.bounds);
        hash.Add(mesh.subMeshCount);
        if (!HashAttribute(mesh, VertexAttribute.Position, ref hash))
        {
            return false;
        }

        mesh.GetVertices(scratch.Vertices);
        HashValues(scratch.Vertices, ref hash);
        if (HashAttribute(mesh, VertexAttribute.Normal, ref hash))
        {
            mesh.GetNormals(scratch.Vertices);
            HashValues(scratch.Vertices, ref hash);
        }

        if (HashAttribute(mesh, VertexAttribute.Tangent, ref hash))
        {
            mesh.GetTangents(scratch.Attributes);
            HashValues(scratch.Attributes, ref hash);
        }

        if (HashAttribute(mesh, VertexAttribute.Color, ref hash))
        {
            mesh.GetColors(scratch.Colors);
            HashValues(scratch.Colors, ref hash);
        }

        for (int channel = 0; channel < 8; channel++)
        {
            if (HashAttribute(mesh, VertexAttribute.TexCoord0 + channel, ref hash))
            {
                mesh.GetUVs(channel, scratch.Attributes);
                HashValues(scratch.Attributes, ref hash);
            }
        }

        for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
        {
            if (mesh.GetIndexCount(submesh) > MaxVertices * 6u)
            {
                return false;
            }

            hash.Add(mesh.GetTopology(submesh));
            mesh.GetIndices(scratch.Indices, submesh);
            HashValues(scratch.Indices, ref hash);
        }

        return true;
    }

    private static bool HashAttribute(Mesh mesh, VertexAttribute attribute, ref HashCode hash)
    {
        bool present = mesh.HasVertexAttribute(attribute);
        hash.Add(present);
        if (present)
        {
            hash.Add(mesh.GetVertexAttributeFormat(attribute));
            hash.Add(mesh.GetVertexAttributeDimension(attribute));
        }

        return present;
    }

    private static void HashValues<T>(List<T> values, ref HashCode hash)
    {
        hash.Add(values.Count);
        foreach (T value in values)
        {
            hash.Add(value);
        }
    }

    private static bool HashMaterials(Renderer renderer, Scratch scratch, ref HashCode hash)
    {
        List<Material> materials = scratch.Materials;
        renderer.GetSharedMaterials(materials);
        if (materials.Count is 0 or > MaxRenderers)
        {
            return false;
        }

        foreach (Material material in materials)
        {
            if (material == null || material.shader == null || !HashMaterial(material, ref hash))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HashMaterial(Material material, ref HashCode hash)
    {
        Shader shader = material.shader;
        if (shader.GetPropertyCount() > 64)
        {
            return false;
        }

        MaterialSchema schema = Schemas.GetValue(shader, static value => new MaterialSchema(value));
        AddIdentity(ref hash, material);
        AddIdentity(ref hash, shader);
        hash.Add(material.renderQueue);
        foreach (LocalKeyword keyword in schema.Keywords)
        {
            hash.Add(material.IsKeywordEnabled(keyword));
        }

        foreach ((int id, ShaderPropertyType type) in schema.Properties)
        {
            if (!HashProperty(material, id, type, ref hash))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HashProperty(
        Material material,
        int id,
        ShaderPropertyType type,
        ref HashCode hash
    )
    {
        switch (type)
        {
            case ShaderPropertyType.Color:
                hash.Add(material.GetColor(id));
                break;
            case ShaderPropertyType.Vector:
                hash.Add(material.GetVector(id));
                break;
            case ShaderPropertyType.Float:
            case ShaderPropertyType.Range:
                hash.Add(material.GetFloat(id));
                break;
            case ShaderPropertyType.Int:
                hash.Add(material.GetInteger(id));
                break;
            case ShaderPropertyType.Texture:
                Texture texture = material.GetTexture(id);
                AddIdentity(ref hash, texture);
                hash.Add(texture != null ? texture.updateCount : 0u);
                hash.Add(material.GetTextureScale(id));
                hash.Add(material.GetTextureOffset(id));
                break;
            default:
                return false;
        }

        return true;
    }

    private static void AddIdentity(ref HashCode hash, object? value) =>
        hash.Add(RuntimeHelpers.GetHashCode(value!));
}
