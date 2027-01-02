using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

internal static class FigureUnityMesh
{
    internal static Mesh Build(
        FigureGeometry input,
        FigureLodKind kind,
        Bounds bounds,
        string namePrefix = "ModsBase"
    )
    {
        Mesh mesh = new() { name = $"{namePrefix} {kind}", indexFormat = IndexFormat.UInt32 };
        try
        {
            ApplyVertices(mesh, input, kind == FigureLodKind.VisualLod1);
            mesh.subMeshCount = input.Slots.Length;
            int[] indices = input.Indices.ToArray();
            for (int i = 0; i < input.Slots.Length; i++)
            {
                FigureRange range = input.Slots[i];
                mesh.SetIndices(
                    indices,
                    range.Start,
                    range.Count,
                    MeshTopology.Triangles,
                    i,
                    calculateBounds: false
                );
            }

            mesh.bounds = bounds;
            mesh.UploadMeshData(markNoLongerReadable: true);
            return mesh;
        }
        catch
        {
            Object.Destroy(mesh);
            throw;
        }
    }

    private static void ApplyVertices(Mesh mesh, FigureGeometry input, bool visual)
    {
        int count = input.Vertices.Length;
        var positions = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            var p = input.Vertices[i].Position;
            positions[i] = new(p.X, p.Y, p.Z);
        }

        mesh.SetVertices(positions);
        if (!visual)
        {
            return;
        }

        var normal = new Vector3[count];
        var tangent = new Vector4[count];
        var uv = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            FigureVertex vertex = input.Vertices[i];
            normal[i] = new(vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z);
            tangent[i] = new(
                vertex.Tangent.X,
                vertex.Tangent.Y,
                vertex.Tangent.Z,
                vertex.Tangent.W
            );
            uv[i] = new(vertex.Uv.X, vertex.Uv.Y);
        }

        mesh.SetNormals(normal);
        mesh.SetTangents(tangent);
        mesh.SetUVs(0, uv);
    }
}
