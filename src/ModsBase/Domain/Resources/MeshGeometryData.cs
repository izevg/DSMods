using System;
using System.Numerics;

namespace DojinshiShop.ModsBase.Domain.Resources;

public sealed class MeshGeometryData
{
    private readonly Vector3[] _vertices;
    private readonly Vector3[] _normals;
    private readonly Vector2[] _uvs;
    private readonly int[] _clothTriangles;
    private readonly int[] _trimTriangles;

    public MeshGeometryData(
        ReadOnlySpan<Vector3> positions,
        ReadOnlySpan<Vector3> normals,
        ReadOnlySpan<Vector2> uvs,
        ReadOnlySpan<int> clothTriangles,
        ReadOnlySpan<int> trimTriangles,
        (Vector3 Min, Vector3 Max) bounds
    )
    {
        _vertices = positions.ToArray();
        _normals = normals.ToArray();
        _uvs = uvs.ToArray();
        _clothTriangles = clothTriangles.ToArray();
        _trimTriangles = trimTriangles.ToArray();
        ValidateVertices(nameof(positions));
        ValidateTriangles(_clothTriangles, nameof(clothTriangles));
        ValidateTriangles(_trimTriangles, nameof(trimTriangles));
        ValidateBounds(bounds.Min, bounds.Max);
        Bounds = bounds;
    }

    public ReadOnlySpan<Vector3> Positions => _vertices;

    public ReadOnlySpan<Vector3> Normals => _normals;

    public ReadOnlySpan<Vector2> Uvs => _uvs;

    public ReadOnlySpan<int> ClothTriangles => _clothTriangles;

    public ReadOnlySpan<int> TrimTriangles => _trimTriangles;

    public (Vector3 Min, Vector3 Max) Bounds { get; }

    private void ValidateVertices(string parameter)
    {
        if (
            _vertices.Length == 0
            || _normals.Length != _vertices.Length
            || _uvs.Length != _vertices.Length
        )
        {
            throw new ArgumentException(
                "Vertices, normals and UVs must have the same nonzero length.",
                parameter
            );
        }

        for (int index = 0; index < _vertices.Length; index++)
        {
            Vector2 uv = _uvs[index];
            if (
                !IsFinite(_vertices[index])
                || !IsFinite(_normals[index])
                || !float.IsFinite(uv.X)
                || !float.IsFinite(uv.Y)
            )
            {
                throw new ArgumentException(
                    $"Vertex {index} has a nonfinite position, normal or UV.",
                    parameter
                );
            }
        }
    }

    private void ValidateTriangles(int[] triangles, string parameter)
    {
        if (triangles.Length % 3 != 0)
        {
            throw new ArgumentException("Triangle indices must occur in triples.", parameter);
        }

        foreach (int index in triangles)
        {
            if ((uint)index >= (uint)_vertices.Length)
            {
                throw new ArgumentOutOfRangeException(
                    parameter,
                    index,
                    "A triangle index is outside the vertex buffer."
                );
            }
        }
    }

    private static void ValidateBounds(Vector3 min, Vector3 max)
    {
        if (
            !IsFinite(min)
            || !IsFinite(max)
            || !IsFinite(max - min)
            || min.X > max.X
            || min.Y > max.Y
            || min.Z > max.Z
        )
        {
            throw new ArgumentException("Mesh bounds must be finite and ordered.", nameof(max));
        }
    }

    private static bool IsFinite(Vector3 vector) =>
        float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
}
