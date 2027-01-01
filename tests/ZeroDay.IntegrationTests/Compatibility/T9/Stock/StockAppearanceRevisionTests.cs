using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StockAppearanceRevisionTests
{
    private static Vector3 s_vertex;
    private static Color s_tint;
    private static Vector4 s_uv7;

    [Fact]
    public void EditingAVertexAtTheSameBoundsCountAndIdentityChangesTheMeshRevision()
    {
        using var fixtures = new ExactPatchScope("tests.stock.mesh-revision");
        var patch = new HarmonyMethod(typeof(StockAppearanceRevisionTests), nameof(MeshSeams));
        MethodInfo hashMesh = AccessTools.DeclaredMethod(typeof(StockBatchRevision), "HashMesh");
        PatchMeshReads(fixtures, patch);
        Mesh mesh = FakeUnityObject.CreateLive<Mesh>();
        int earlier = MeshRevision(hashMesh, mesh, new Vector3(0.1f, 0f, 0f));

        int changed = MeshRevision(hashMesh, mesh, new Vector3(0.2f, 0f, 0f));

        Assert.NotEqual(earlier, changed);
    }

    [Fact]
    public void EditingUv7ChangesTheRevisionWithoutReadingAbsentChannels()
    {
        using var fixtures = new ExactPatchScope("tests.stock.mesh-uv7");
        PatchMeshReads(
            fixtures,
            new HarmonyMethod(typeof(StockAppearanceRevisionTests), nameof(MeshSeams))
        );
        MethodInfo hashMesh = AccessTools.DeclaredMethod(typeof(StockBatchRevision), "HashMesh");
        Mesh mesh = FakeUnityObject.CreateLive<Mesh>();
        s_uv7 = Vector4.zero;
        int earlier = MeshRevision(hashMesh, mesh, Vector3.zero);

        s_uv7 = Vector4.one;
        int changed = MeshRevision(hashMesh, mesh, Vector3.zero);

        Assert.NotEqual(earlier, changed);
    }

    private static void PatchMeshReads(ExactPatchScope fixtures, HarmonyMethod patch)
    {
        fixtures.Patch(
            AccessTools.DeclaredMethod(typeof(StockBatchRevision), "HashMeshContent"),
            transpiler: patch
        );
        fixtures.Patch(
            AccessTools.DeclaredMethod(typeof(StockBatchRevision), "HashAttribute"),
            transpiler: patch
        );
    }

    [Fact]
    public void EditingTintInPlaceChangesTheMaterialPropertyRevision()
    {
        using var fixtures = new ExactPatchScope("tests.stock.tint-revision");
        MethodInfo hashProperty = AccessTools.DeclaredMethod(
            typeof(StockBatchRevision),
            "HashProperty"
        );
        fixtures.Patch(
            hashProperty,
            transpiler: new HarmonyMethod(
                typeof(StockAppearanceRevisionTests),
                nameof(MaterialSeam)
            )
        );
        Material material = FakeUnityObject.CreateLive<Material>();
        int earlier = TintRevision(hashProperty, material, new Color(0.2f, 0.5f, 0.5f));

        int changed = TintRevision(hashProperty, material, new Color(0.6f, 0.5f, 0.5f));

        Assert.NotEqual(earlier, changed);
    }

    private static int MeshRevision(MethodInfo method, Mesh mesh, Vector3 point)
    {
        s_vertex = point;
        object scratch = Activator.CreateInstance(
            AccessTools.Inner(typeof(StockBatchRevision), "Scratch"),
            nonPublic: true
        )!;
        object[] arguments = [mesh, scratch, new HashCode()];
        Assert.Equal(true, method.Invoke(null, arguments));
        return ((HashCode)arguments[^1]).ToHashCode();
    }

    private static int TintRevision(MethodInfo method, Material material, Color tint)
    {
        s_tint = tint;
        object[] arguments = [material, 13, ShaderPropertyType.Color, new HashCode()];
        Assert.Equal(true, method.Invoke(null, arguments));
        return ((HashCode)arguments[^1]).ToHashCode();
    }

    private static IEnumerable<CodeInstruction> MaterialSeam(IEnumerable<CodeInstruction> incoming)
    {
        foreach (CodeInstruction instruction in incoming)
        {
            if (
                instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(Material)
                && string.Equals(method.Name, nameof(Material.GetColor), StringComparison.Ordinal)
            )
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(
                    typeof(StockAppearanceRevisionTests),
                    nameof(Tint)
                );
            }
            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> MeshSeams(IEnumerable<CodeInstruction> incoming)
    {
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(Mesh))
            {
                string? replacement = method.Name switch
                {
                    "get_isReadable" => nameof(Readable),
                    "get_vertexCount" or "get_subMeshCount" => nameof(One),
                    "get_bounds" => nameof(Bounds),
                    nameof(Mesh.HasVertexAttribute) => nameof(HasAttribute),
                    nameof(Mesh.GetVertexAttributeFormat) => nameof(AttributeFormat),
                    nameof(Mesh.GetVertexAttributeDimension) => nameof(AttributeDimension),
                    nameof(Mesh.GetVertices) => nameof(Vertices),
                    nameof(Mesh.GetNormals) => nameof(Vectors),
                    nameof(Mesh.GetTangents) => nameof(Attributes),
                    nameof(Mesh.GetColors) => nameof(Colors),
                    nameof(Mesh.GetUVs) => nameof(Uvs),
                    nameof(Mesh.GetIndexCount) => nameof(IndexCount),
                    nameof(Mesh.GetTopology) => nameof(Topology),
                    nameof(Mesh.GetIndices) => nameof(Indices),
                    _ => null,
                };
                if (replacement is not null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.DeclaredMethod(
                        typeof(StockAppearanceRevisionTests),
                        replacement
                    );
                }
            }
            yield return instruction;
        }
    }

    private static Color Tint(Material _, int __) => s_tint;

    private static bool Readable(Mesh _) => true;

    private static int One(Mesh _) => 1;

    private static Bounds Bounds(Mesh _) => new(Vector3.zero, Vector3.one);

    private static void Vertices(Mesh _, List<Vector3> result)
    {
        result.Clear();
        result.Add(s_vertex);
    }

    private static void Vectors(Mesh _, List<Vector3> result) => result.Clear();

    private static void Attributes(Mesh _, List<Vector4> result) => result.Clear();

    private static void Colors(Mesh _, List<Color32> result) => result.Clear();

    private static bool HasAttribute(Mesh _, VertexAttribute attribute) =>
        attribute is VertexAttribute.Position or VertexAttribute.TexCoord7;

    private static VertexAttributeFormat AttributeFormat(Mesh _, VertexAttribute __) =>
        VertexAttributeFormat.Float32;

    private static int AttributeDimension(Mesh _, VertexAttribute __) => 3;

    private static void Uvs(Mesh _, int channel, List<Vector4> result)
    {
        Assert.Equal(7, channel);
        result.Clear();
        result.Add(s_uv7);
    }

    private static uint IndexCount(Mesh _, int __) => 1u;

    private static MeshTopology Topology(Mesh _, int __) => MeshTopology.Points;

    private static void Indices(Mesh _, List<int> result, int __)
    {
        result.Clear();
        result.Add(0);
    }
}
