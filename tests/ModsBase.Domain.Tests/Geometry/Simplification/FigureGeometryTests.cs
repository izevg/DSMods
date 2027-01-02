using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Geometry.Simplification;

public sealed class FigureGeometryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VisualSimplificationPreservesNonemptyMaterialRangesAndUvSeams(bool reversed)
    {
        FigureGeometry source = Grid(reversed);
        FigureGeometry reduced = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.VisualLod1)
        );
        Assert.InRange((double)reduced.Indices.Length / source.Indices.Length, 0.15d, 0.20d);
        Assert.Equal(2, reduced.Slots.Length);
        AssertSlotRanges(reduced, reversed);
        byte[] key = FigureCacheFormat.GeometryKey(
            [
                [1, 2],
                [3],
            ],
            FigureLodKind.VisualLod1
        );
        byte[] first = Assert.IsType<byte[]>(
            FigureCacheFormat.Encode(reduced, FigureLodKind.VisualLod1, key)
        );
        FigureGeometry repeat = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.VisualLod1)
        );
        Assert.Equal(first, FigureCacheFormat.Encode(repeat, FigureLodKind.VisualLod1, key));
    }

    [Fact]
    public void ProxyVoxelizesAnOpenSourceAndReturnsAClosedSingleSlotMesh()
    {
        Vector3[] points =
        [
            new(0, 0, 0),
            new(0.12f, 0, 0),
            new(0.12f, 0, 0.12f),
            new(0, 0, 0.12f),
            new(0, 1, 0),
            new(0.12f, 1, 0),
            new(0.12f, 1, 0.12f),
            new(0, 1, 0.12f),
        ];
        int[] faces =
        [
            0,
            2,
            1,
            0,
            3,
            2,
            0,
            1,
            5,
            0,
            5,
            4,
            1,
            2,
            6,
            1,
            6,
            5,
            2,
            3,
            7,
            2,
            7,
            6,
            3,
            0,
            4,
            3,
            4,
            7,
        ];
        FigureGeometry source = new(
            points.Select(static p => new FigureVertex(p, default, default, default)).ToArray(),
            faces,
            [new(0, faces.Length, 0, 0, points.Length)]
        );
        Assert.False(FigureSimplifier.IsClosed(source));

        FigureGeometry proxy = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.ShadowProxy)
        );
        Assert.InRange(proxy.Indices.Length / 3, 600, 1200);
        Assert.Equal(1, proxy.Slots.Length);
        Assert.True(FigureSimplifier.IsClosed(proxy));
    }

    [Fact]
    public void IndexDecoderAppliesBaseVerticesAndRejectsOverflowsOrWrongSlotBounds()
    {
        byte[] buffer = [88, 0, 0, 0, 1, 0, 2, 0, 4, 0, 5, 0, 6, 0];
        Assert.Equal(
            new[] { 2, 3, 4, 0, 1, 2 },
            FigureIndices.Decode(buffer, false, 5, [new(1, 3, 2, 2, 3), new(4, 3, -4, 0, 3)])
        );
        Assert.Null(FigureIndices.Decode(buffer, false, 5, [new(1, 3, int.MaxValue, 0, 5)]));
        Assert.Null(FigureIndices.Decode(buffer, false, 5, [new(4, 3, -4, 1, 4)]));
    }

    [Fact]
    public void CacheRejectsCorruptionAndKeyOrKindMismatch()
    {
        FigureGeometry source = Grid(reversed: false);
        byte[] key = FigureCacheFormat.GeometryKey(
            [
                [1],
                [2, 3],
            ],
            FigureLodKind.VisualLod1
        );
        byte[] other = FigureCacheFormat.GeometryKey(
            [
                [1, 2],
                [3],
            ],
            FigureLodKind.VisualLod1
        );
        byte[] payload = Assert.IsType<byte[]>(
            FigureCacheFormat.Encode(source, FigureLodKind.VisualLod1, key)
        );
        Assert.NotNull(FigureCacheFormat.Decode(payload, FigureLodKind.VisualLod1, key));
        Assert.Null(FigureCacheFormat.Decode(payload, FigureLodKind.VisualLod1, other));
        Assert.Null(FigureCacheFormat.Decode(payload, FigureLodKind.ShadowProxy, key));
        payload[payload.Length - 1] ^= 1;
        Assert.Null(FigureCacheFormat.Decode(payload, FigureLodKind.VisualLod1, key));
    }

    [Fact]
    public void CacheFormatVerifiesFixedFlodV1HeaderAndRejectsHeaderLengthAndMagicCorruption()
    {
        FigureGeometry triangle = new(
            [
                new(new(0f, 0f, 0f), Vector3.UnitZ, new(1f, 0f, 0f, 1f), new(0f, 0f)),
                new(new(1f, 0f, 0f), Vector3.UnitZ, new(1f, 0f, 0f, 1f), new(1f, 0f)),
                new(new(0f, 1f, 0f), Vector3.UnitZ, new(1f, 0f, 0f, 1f), new(0f, 1f)),
            ],
            [0, 1, 2],
            [new(0, 3, 0, 0, 3)]
        );
        byte[] key = FigureCacheFormat.GeometryKey(
            [
                [7, 8, 9],
            ],
            FigureLodKind.ShadowProxy
        );
        byte[] encoded = Assert.IsType<byte[]>(
            FigureCacheFormat.Encode(triangle, FigureLodKind.ShadowProxy, key)
        );

        Assert.Equal((byte)'F', encoded[0]);
        Assert.Equal((byte)'L', encoded[1]);
        Assert.Equal((byte)'O', encoded[2]);
        Assert.Equal((byte)'D', encoded[3]);
        Assert.Equal(1, encoded[4]);
        Assert.Equal(0, encoded[5]);
        Assert.Equal((byte)FigureLodKind.ShadowProxy, encoded[6]);
        Assert.Equal(FigureCacheFormat.HeaderSize + 12 + 3 * 12 + 3 * 4 + 8, encoded.Length);

        byte[] badMagic = (byte[])encoded.Clone();
        badMagic[0] ^= 0xFF;
        Assert.Null(FigureCacheFormat.Decode(badMagic, FigureLodKind.ShadowProxy, key));

        byte[] badVersion = (byte[])encoded.Clone();
        badVersion[4] = 2;
        Assert.Null(FigureCacheFormat.Decode(badVersion, FigureLodKind.ShadowProxy, key));

        byte[] truncated = encoded[..^4];
        Assert.Null(FigureCacheFormat.Decode(truncated, FigureLodKind.ShadowProxy, key));
    }

    [Fact]
    public void CancellationAndScreenSpaceThresholdsRetainTheSource()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Null(
            FigureSimplifier.Reduce(Grid(false), FigureLodKind.VisualLod1, cancellation.Token)
        );
        Assert.False(FigureLodPolicy.Reduce(false, 2.2f, 0.1f));
        Assert.True(FigureLodPolicy.Reduce(false, 2.21f, 0.1f));
        Assert.True(FigureLodPolicy.Reduce(true, 1.8f, 0.12f));
        Assert.False(FigureLodPolicy.Reduce(true, 1.79f, 0.12f));
        Assert.False(FigureLodPolicy.Reduce(true, 6f, 0.121f));
        Assert.False(FigureLodPolicy.Reduce(true, 6f, float.NaN));
    }

    [Fact]
    public void StreamDecoderSupportsShipping32ByteLayoutWithFloat16x4Normal()
    {
        const int stride = 32;
        Vector3[] positions = [new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)];
        Vector3[] normals = [new(0f, 0f, 1f), new(0f, 0.5f, 0.5f), new(-0.5f, 0f, 0.5f)];
        Vector4[] tangents = [new(1f, 0f, 0f, 1f), new(0f, 1f, 0f, -1f), new(0f, 0f, 1f, 1f)];
        Vector2[] uvs = [new(0f, 0f), new(0.5f, 0.25f), new(0.25f, 0.75f)];
        byte[] vertices = PackShipping32ByteVertices(positions, normals, tangents, uvs);
        byte[] indices = [0, 0, 1, 0, 2, 0];
        FigureChannel[] channels =
        [
            new(0, 0, stride, 3, Half: false),
            new(0, 12, stride, 4, Half: true),
            new(0, 20, stride, 4, Half: true),
            new(0, 28, stride, 2, Half: true),
        ];
        FigureRange[] ranges = [new(0, 3, 0, 0, positions.Length)];

        FigureGeometry decoded = Assert.IsType<FigureGeometry>(
            FigureStreams.Decode(
                [vertices, indices],
                channels,
                ranges,
                positions.Length,
                wide: false,
                new(0f, 0f, 0f),
                new(1f, 1f, 0f),
                CancellationToken.None
            )
        );
        Assert.Equal(positions.Length, decoded.Vertices.Length);
        AssertVerticesMatch(decoded, positions, normals, tangents, uvs);

        FigureChannel[] badNormal =
        [
            channels[0],
            new(0, 12, stride, 2, Half: true),
            channels[2],
            channels[3],
        ];
        Assert.Null(
            FigureStreams.Decode(
                [vertices, indices],
                badNormal,
                ranges,
                positions.Length,
                wide: false,
                new(0f, 0f, 0f),
                new(1f, 1f, 0f),
                CancellationToken.None
            )
        );
        AssertFloat32x4NormalDecodes(positions, normals, tangents, uvs, indices, ranges);
    }

    private static void AssertFloat32x4NormalDecodes(
        Vector3[] positions,
        Vector3[] normals,
        Vector4[] tangents,
        Vector2[] uvs,
        byte[] indices,
        FigureRange[] ranges
    )
    {
        const int stride = 52;
        byte[] vertices = new byte[positions.Length * stride];
        for (int i = 0; i < positions.Length; i++)
        {
            int o = i * stride;
            WriteFloat(vertices, o + 0, positions[i].X);
            WriteFloat(vertices, o + 4, positions[i].Y);
            WriteFloat(vertices, o + 8, positions[i].Z);
            WriteFloat(vertices, o + 12, normals[i].X);
            WriteFloat(vertices, o + 16, normals[i].Y);
            WriteFloat(vertices, o + 20, normals[i].Z);
            WriteFloat(vertices, o + 24, float.NaN);
            WriteFloat(vertices, o + 28, tangents[i].X);
            WriteFloat(vertices, o + 32, tangents[i].Y);
            WriteFloat(vertices, o + 36, tangents[i].Z);
            WriteFloat(vertices, o + 40, tangents[i].W);
            WriteFloat(vertices, o + 44, uvs[i].X);
            WriteFloat(vertices, o + 48, uvs[i].Y);
        }

        FigureChannel[] channels =
        [
            new(0, 0, stride, 3, Half: false),
            new(0, 12, stride, 4, Half: false),
            new(0, 28, stride, 4, Half: false),
            new(0, 44, stride, 2, Half: false),
        ];
        FigureGeometry decoded = Assert.IsType<FigureGeometry>(
            FigureStreams.Decode(
                [vertices, indices],
                channels,
                ranges,
                positions.Length,
                wide: false,
                new(0f, 0f, 0f),
                new(1f, 1f, 0f),
                CancellationToken.None
            )
        );
        for (int i = 0; i < positions.Length; i++)
        {
            Assert.Equal(normals[i], decoded.Vertices[i].Normal);
        }
    }

    private static byte[] PackShipping32ByteVertices(
        Vector3[] positions,
        Vector3[] normals,
        Vector4[] tangents,
        Vector2[] uvs
    )
    {
        const int stride = 32;
        byte[] vertices = new byte[positions.Length * stride];
        for (int i = 0; i < positions.Length; i++)
        {
            int o = i * stride;
            WriteFloat(vertices, o + 0, positions[i].X);
            WriteFloat(vertices, o + 4, positions[i].Y);
            WriteFloat(vertices, o + 8, positions[i].Z);
            WriteHalf(vertices, o + 12, normals[i].X);
            WriteHalf(vertices, o + 14, normals[i].Y);
            WriteHalf(vertices, o + 16, normals[i].Z);
            WriteUInt16(vertices, o + 18, 0x7FFF);
            WriteHalf(vertices, o + 20, tangents[i].X);
            WriteHalf(vertices, o + 22, tangents[i].Y);
            WriteHalf(vertices, o + 24, tangents[i].Z);
            WriteHalf(vertices, o + 26, tangents[i].W);
            WriteHalf(vertices, o + 28, uvs[i].X);
            WriteHalf(vertices, o + 30, uvs[i].Y);
        }

        return vertices;
    }

    [Fact]
    public void LargeMultiSubmeshWithUvSeamsAndOpenEdgesSimplifiesToLod1Target()
    {
        FigureGeometry source = MultiSubmeshFigure(rows: 50, cols: 60, slots: 4);
        int inputTriangles = source.Indices.Length / 3;
        Assert.True(inputTriangles >= 20_000, $"Expected 20k+ triangles, got {inputTriangles}.");

        FigureGeometry reduced = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.VisualLod1)
        );
        Assert.True(reduced.IsValid(visual: true));
        Assert.Equal(4, reduced.Slots.Length);
        Assert.InRange((double)reduced.Indices.Length / source.Indices.Length, 0.15d, 0.20d);
        AssertAllSlotsNonEmpty(reduced);
        AssertAllUvsPositive(reduced);
    }

    [Fact]
    public void HighPinningSeamHeavyMeshReachesLod1TargetWithoutPrematureHeapExhaustion()
    {
        FigureGeometry source = SeamHeavyFigure(rows: 42, cols: 50, slots: 5);
        int inputTriangles = source.Indices.Length / 3;
        Assert.True(inputTriangles >= 21_000, $"Expected 21k+ triangles, got {inputTriangles}.");

        FigureGeometry reduced = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.VisualLod1)
        );
        Assert.True(reduced.IsValid(visual: true));
        Assert.Equal(5, reduced.Slots.Length);
        Assert.InRange((double)reduced.Indices.Length / source.Indices.Length, 0.15d, 0.20d);
        AssertAllSlotsNonEmpty(reduced);
        AssertAllUvsPositive(reduced);
    }

    [Fact]
    public void VisualSimplificationNeverFlipsOrDegeneratesSmallPositiveUvTriangles()
    {
        // Float16-scale UVs (~1/2048 step -> signed UV area ~+2.38e-7) must never collapse
        // through 0 area into a negative (flipped) triangle or create new UV degeneracies.
        FigureGeometry source = SmallPositiveUvGrid(size: 16, uvStep: 1f / 2048f);
        AssertAllUvsPositive(source);

        FigureGeometry reduced = Assert.IsType<FigureGeometry>(
            FigureSimplifier.Reduce(source, FigureLodKind.VisualLod1)
        );
        Assert.True(reduced.IsValid(visual: true));
        Assert.InRange((double)reduced.Indices.Length / source.Indices.Length, 0.15d, 0.20d);
        AssertAllUvsPositive(reduced);
    }

    private static void AssertAllUvsPositive(FigureGeometry geometry)
    {
        for (int i = 0; i < geometry.Indices.Length; i += 3)
        {
            Vector2 a = geometry.Vertices[geometry.Indices[i]].Uv;
            Vector2 b = geometry.Vertices[geometry.Indices[i + 1]].Uv;
            Vector2 c = geometry.Vertices[geometry.Indices[i + 2]].Uv;
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            Assert.True(area > 1e-12f, $"Triangle {i / 3} had non-positive UV area {area}.");
        }
    }

    private static FigureGeometry SmallPositiveUvGrid(int size, float uvStep)
    {
        var vertices = new List<FigureVertex>();
        var indices = new List<int>();
        for (int y = 0; y <= size; y++)
        {
            for (int x = 0; x <= size; x++)
            {
                // Slight non-planar ridge + jagged UV boundary that tempts zero-area UV collapse.
                float z = 0.01f * MathF.Sin(x * 0.7f) * MathF.Cos(y * 0.7f);
                float u = x * uvStep + ((x & 1) == 1 && y > 0 && y < size ? uvStep * 0.25f : 0f);
                float v = y * uvStep;
                vertices.Add(new(new(x, y, z), Vector3.UnitZ, new(1f, 0f, 0f, 1f), new(u, v)));
                if (x > 0 && y > 0)
                {
                    int a = (y - 1) * (size + 1) + x - 1;
                    int b = a + 1;
                    int d = a + size + 1;
                    indices.AddRange([a, b, d, b, d + 1, d]);
                }
            }
        }

        return new(
            vertices.ToArray(),
            indices.ToArray(),
            [new(0, indices.Count, 0, 0, vertices.Count)]
        );
    }

    private static FigureGeometry SeamHeavyFigure(int rows, int cols, int slots)
    {
        var vertices = new List<FigureVertex>();
        var indices = new List<int>();
        var ranges = new FigureRange[slots];
        int halfCols = cols / 2;
        for (int slot = 0; slot < slots; slot++)
        {
            int start = vertices.Count;
            int indexStart = indices.Count;
            float tangentSign = (slot & 1) == 0 ? 1f : -1f;
            for (int half = 0; half < 2; half++)
            {
                int halfStart = vertices.Count;
                for (int r = 0; r <= rows; r++)
                {
                    float v = (float)r / rows;
                    float y = slot * 0.4f + v * 0.4f;
                    for (int c = 0; c <= halfCols; c++)
                    {
                        int gc = half * halfCols + c;
                        float u = (float)gc / cols;
                        float angle = u * MathF.PI * 1.9f;
                        float radius = 0.22f + 0.025f * MathF.Sin(y * 5f + angle * 2f);
                        Vector3 pos = new(MathF.Cos(angle) * radius, y, MathF.Sin(angle) * radius);
                        Vector3 normal = Vector3.Normalize(
                            new(MathF.Cos(angle), 0.1f, MathF.Sin(angle))
                        );
                        Vector3 tangent = Vector3.Normalize(
                            new(-MathF.Sin(angle), 0f, MathF.Cos(angle))
                        );
                        // Split UV island across the vertical half-seam while welding 3D positions.
                        float uvU = (float)c / halfCols + half * 1.5f + slot * 4f;
                        vertices.Add(new(pos, normal, new(tangent, tangentSign), new(uvU, v)));
                        if (r > 0 && c > 0)
                        {
                            int a = halfStart + (r - 1) * (halfCols + 1) + c - 1;
                            int b = a + 1;
                            int d = a + halfCols + 1;
                            indices.AddRange([a, b, d, b, d + 1, d]);
                        }
                    }
                }
            }

            ranges[slot] = new(
                indexStart,
                indices.Count - indexStart,
                0,
                start,
                vertices.Count - start
            );
        }

        return new(vertices.ToArray(), indices.ToArray(), ranges);
    }

    private static void AssertVerticesMatch(
        FigureGeometry decoded,
        Vector3[] positions,
        Vector3[] normals,
        Vector4[] tangents,
        Vector2[] uvs
    )
    {
        for (int i = 0; i < positions.Length; i++)
        {
            Assert.Equal(positions[i], decoded.Vertices[i].Position);
            Assert.Equal(normals[i], decoded.Vertices[i].Normal);
            Assert.Equal(tangents[i], decoded.Vertices[i].Tangent);
            Assert.Equal(uvs[i], decoded.Vertices[i].Uv);
        }
    }

    private static void AssertAllSlotsNonEmpty(FigureGeometry reduced)
    {
        foreach (FigureRange slot in reduced.Slots)
        {
            Assert.True(slot.Count > 0);
        }
    }

    private static void WriteFloat(byte[] buffer, int offset, float value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(
            buffer.AsSpan(offset, 4),
            BitConverter.SingleToInt32Bits(value)
        );

    private static void WriteUInt16(byte[] buffer, int offset, ushort value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
            buffer.AsSpan(offset, 2),
            value
        );

    private static void WriteHalf(byte[] buffer, int offset, float value) =>
        WriteUInt16(buffer, offset, BitConverter.HalfToUInt16Bits((Half)value));

    private static FigureGeometry MultiSubmeshFigure(int rows, int cols, int slots)
    {
        var vertices = new List<FigureVertex>();
        var indices = new List<int>();
        var ranges = new FigureRange[slots];
        for (int slot = 0; slot < slots; slot++)
        {
            int start = vertices.Count;
            int indexStart = indices.Count;
            float tangentSign = (slot & 1) == 0 ? 1f : -1f;
            bool closedSeam = slot < slots - 1;
            for (int r = 0; r <= rows; r++)
            {
                float v = (float)r / rows;
                float y = slot * 0.5f + v * 0.5f;
                for (int c = 0; c <= cols; c++)
                {
                    float u = (float)c / cols;
                    float angle =
                        closedSeam && c == cols
                            ? 0f
                            : u * (closedSeam ? MathF.PI * 2f : MathF.PI * 1.5f);
                    float radius = 0.25f + 0.03f * MathF.Sin(y * MathF.PI);
                    Vector3 pos = new(MathF.Cos(angle) * radius, y, MathF.Sin(angle) * radius);
                    Vector3 normal = Vector3.Normalize(
                        new(MathF.Cos(angle), 0.1f, MathF.Sin(angle))
                    );
                    Vector3 tangent = Vector3.Normalize(
                        new(-MathF.Sin(angle), 0f, MathF.Cos(angle))
                    );
                    vertices.Add(
                        new(pos, normal, new(tangent, tangentSign), new(u + slot * 2f, v))
                    );
                    if (r > 0 && c > 0)
                    {
                        int a = start + (r - 1) * (cols + 1) + c - 1;
                        int b = a + 1;
                        int d = a + cols + 1;
                        indices.AddRange([a, b, d, b, d + 1, d]);
                    }
                }
            }

            ranges[slot] = new(
                indexStart,
                indices.Count - indexStart,
                0,
                start,
                vertices.Count - start
            );
        }

        return new(vertices.ToArray(), indices.ToArray(), ranges);
    }

    private static void AssertSlotRanges(FigureGeometry reduced, bool reversed)
    {
        for (int slot = 0; slot < 2; slot++)
        {
            FigureRange range = reduced.Slots[slot];
            Assert.True(range.Count > 0);
            bool right = (slot == 1) != reversed;
            for (int i = range.Start; i < range.Start + range.Count; i++)
            {
                FigureVertex vertex = reduced.Vertices[reduced.Indices[i]];
                Assert.InRange(vertex.Position.X, right ? 0f : -1f, right ? 1f : 0f);
                Assert.InRange(vertex.Uv.X, right ? 2f : 0f, right ? 3f : 1f);
                Assert.Equal(right ? -1f : 1f, vertex.Tangent.W);
            }
        }
    }

    private static FigureGeometry Grid(bool reversed)
    {
        const int size = 20;
        var vertices = new List<FigureVertex>();
        var indices = new List<int>();
        var ranges = new FigureRange[2];
        for (int slot = 0; slot < ranges.Length; slot++)
        {
            int start = vertices.Count;
            int indexStart = indices.Count;
            bool right = (slot == 1) != reversed;
            for (int y = 0; y <= size; y++)
            {
                for (int x = 0; x <= size; x++)
                {
                    float u = (float)x / size;
                    float v = (float)y / size;
                    vertices.Add(
                        new(
                            new(u + (right ? 0f : -1f), v, 0),
                            Vector3.UnitZ,
                            new(1, 0, 0, right ? -1f : 1f),
                            new(u + (right ? 2f : 0f), v)
                        )
                    );
                    if (x > 0 && y > 0)
                    {
                        int a = start + (y - 1) * (size + 1) + x - 1;
                        int b = a + 1;
                        int c = a + size + 1;
                        indices.AddRange([a, b, c, b, c + 1, c]);
                    }
                }
            }

            ranges[slot] = new(
                indexStart,
                indices.Count - indexStart,
                0,
                start,
                vertices.Count - start
            );
        }

        return new(vertices.ToArray(), indices.ToArray(), ranges);
    }
}
