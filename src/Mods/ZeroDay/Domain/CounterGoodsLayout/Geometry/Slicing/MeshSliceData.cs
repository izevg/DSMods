using System;
using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout.Slicing;

public sealed class MeshUvChannel
{
    private readonly Vector4[] _values;

    public MeshUvChannel(int channel, int dimension, Vector4[] values)
    {
        if (channel is < 0 or > 7)
        {
            throw new ArgumentOutOfRangeException(
                nameof(channel),
                channel,
                "UV channel must be in [0, 7]."
            );
        }

        if (dimension is < 2 or > 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dimension),
                dimension,
                "UV channel dimension must be 2, 3, or 4."
            );
        }

        _values = values ?? throw new ArgumentNullException(nameof(values));
        Channel = channel;
        Dimension = dimension;
    }

    public int Channel { get; }

    public int Dimension { get; }

    public ReadOnlySpan<Vector4> Values => _values;
}

public sealed class MeshSliceData
{
    private readonly Vector3[] _positions;
    private readonly Vector3[]? _normals;
    private readonly Vector4[]? _tangents;
    private readonly Vector4[]? _colors;
    private readonly MeshUvChannel[] _uvChannels;
    private readonly int[][] _submeshes;

    public MeshSliceData(
        Vector3[] positions,
        Vector3[]? normals,
        Vector4[]? tangents,
        Vector4[]? colors,
        MeshUvChannel[] uvChannels,
        int[][] submeshes
    )
    {
        _positions = positions ?? throw new ArgumentNullException(nameof(positions));
        _normals = normals;
        _tangents = tangents;
        _colors = colors;
        _uvChannels = uvChannels ?? throw new ArgumentNullException(nameof(uvChannels));
        _submeshes = submeshes ?? throw new ArgumentNullException(nameof(submeshes));

        ValidateVector3(_positions, _positions.Length, nameof(positions), requireNonEmpty: true);
        ValidateOptionalVector3(_normals, _positions.Length, nameof(normals));
        ValidateOptionalVector4(_tangents, _positions.Length, nameof(tangents));
        ValidateOptionalVector4(_colors, _positions.Length, nameof(colors));
        ValidateUvChannels(_uvChannels, _positions.Length, nameof(uvChannels));
        ValidateSubmeshes(_submeshes, _positions.Length, nameof(submeshes));
        Bounds = ComputeBounds(_positions);
    }

    public int VertexCount => _positions.Length;

    public int SubmeshCount => _submeshes.Length;

    public ReadOnlySpan<Vector3> Positions => _positions;

    public bool HasNormals => _normals is not null;

    public ReadOnlySpan<Vector3> Normals => _normals;

    public bool HasTangents => _tangents is not null;

    public ReadOnlySpan<Vector4> Tangents => _tangents;

    public bool HasColors => _colors is not null;

    public ReadOnlySpan<Vector4> Colors => _colors;

    public IReadOnlyList<MeshUvChannel> UvChannels => _uvChannels;

    public (Vector3 Min, Vector3 Max) Bounds { get; }

    public ReadOnlySpan<int> SubmeshTriangles(int submeshIndex) => _submeshes[submeshIndex];

    private static void ValidateVector3(
        Vector3[] values,
        int expectedLength,
        string paramName,
        bool requireNonEmpty
    )
    {
        if (requireNonEmpty && values.Length == 0)
        {
            throw new ArgumentException("Mesh must contain at least one vertex.", paramName);
        }

        if (values.Length != expectedLength)
        {
            throw new ArgumentException("Attribute count must match vertex count.", paramName);
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (!IsFinite(values[i]))
            {
                throw new ArgumentException($"Vertex {i} has a non-finite value.", paramName);
            }
        }
    }

    private static void ValidateOptionalVector3(
        Vector3[]? values,
        int expectedLength,
        string paramName
    )
    {
        if (values is not null)
        {
            ValidateVector3(values, expectedLength, paramName, requireNonEmpty: false);
        }
    }

    private static void ValidateOptionalVector4(
        Vector4[]? values,
        int expectedLength,
        string paramName
    )
    {
        if (values is null)
        {
            return;
        }

        if (values.Length != expectedLength)
        {
            throw new ArgumentException("Attribute count must match vertex count.", paramName);
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (!IsFinite(values[i]))
            {
                throw new ArgumentException($"Vertex {i} has a non-finite value.", paramName);
            }
        }
    }

    private static void ValidateUvChannels(
        MeshUvChannel[] uvChannels,
        int expectedLength,
        string paramName
    )
    {
        for (int c = 0; c < uvChannels.Length; c++)
        {
            ReadOnlySpan<Vector4> values = uvChannels[c].Values;
            if (values.Length != expectedLength)
            {
                throw new ArgumentException(
                    $"UV channel {uvChannels[c].Channel} count must match vertex count.",
                    paramName
                );
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (!IsFinite(values[i]))
                {
                    throw new ArgumentException(
                        $"UV channel {uvChannels[c].Channel} vertex {i} is non-finite.",
                        paramName
                    );
                }
            }
        }
    }

    private static void ValidateSubmeshes(int[][] submeshes, int vertexCount, string paramName)
    {
        if (submeshes.Length == 0)
        {
            throw new ArgumentException("Mesh must contain at least one submesh.", paramName);
        }

        for (int s = 0; s < submeshes.Length; s++)
        {
            int[] triangles =
                submeshes[s]
                ?? throw new ArgumentException($"Submesh {s} triangle array is null.", paramName);
            if (triangles.Length % 3 != 0)
            {
                throw new ArgumentException(
                    $"Submesh {s} triangle count must be a multiple of 3.",
                    paramName
                );
            }

            for (int i = 0; i < triangles.Length; i++)
            {
                if ((uint)triangles[i] >= (uint)vertexCount)
                {
                    throw new ArgumentOutOfRangeException(
                        paramName,
                        triangles[i],
                        $"Submesh {s} references out-of-range vertex {triangles[i]}."
                    );
                }
            }
        }
    }

    private static (Vector3 Min, Vector3 Max) ComputeBounds(Vector3[] positions)
    {
        Vector3 min = positions[0];
        Vector3 max = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            min = Vector3.Min(min, positions[i]);
            max = Vector3.Max(max, positions[i]);
        }

        return (min, max);
    }

    internal static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    internal static bool IsFinite(Vector4 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
}
