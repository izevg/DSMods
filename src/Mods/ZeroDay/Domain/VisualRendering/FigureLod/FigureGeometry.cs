using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

public enum FigureLodKind
{
    None = 0,
    ShadowProxy = 1,
    VisualLod1 = 2,
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FigureVertex(
    Vector3 Position,
    Vector3 Normal,
    Vector4 Tangent,
    Vector2 Uv
)
{
    public Vector3 Position { get; } = Position;
    public Vector3 Normal { get; } = Normal;
    public Vector4 Tangent { get; } = Tangent;
    public Vector2 Uv { get; } = Uv;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FigureRange(
    int Start,
    int Count,
    int BaseVertex,
    int FirstVertex,
    int VertexCount
)
{
    public int Start { get; } = Start;
    public int Count { get; } = Count;
    public int BaseVertex { get; } = BaseVertex;
    public int FirstVertex { get; } = FirstVertex;
    public int VertexCount { get; } = VertexCount;
}

public sealed class FigureGeometry(FigureVertex[] vertices, int[] indices, FigureRange[] slots)
{
    public ReadOnlySpan<FigureVertex> Vertices => vertices;
    public ReadOnlySpan<int> Indices => indices;
    public ReadOnlySpan<FigureRange> Slots => slots;

    public bool IsValid(bool visual)
    {
        if (Vertices.Length < 3 || Slots.Length == 0 || (!visual && Slots.Length != 1))
        {
            return false;
        }

        foreach (FigureVertex vertex in Vertices)
        {
            if (
                !Finite(vertex.Position)
                || (
                    visual
                    && (
                        !Finite(vertex.Normal)
                        || !Finite(new(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z))
                        || !float.IsFinite(vertex.Tangent.W)
                        || !float.IsFinite(vertex.Uv.X)
                        || !float.IsFinite(vertex.Uv.Y)
                    )
                )
            )
            {
                return false;
            }
        }

        int end = 0;
        foreach (FigureRange slot in Slots)
        {
            if (
                slot.Start != end
                || slot.Count <= 0
                || slot.Count % 3 != 0
                || slot.Count > Indices.Length - end
                || slot.BaseVertex != 0
                || slot.FirstVertex < 0
                || slot.VertexCount <= 0
                || slot.VertexCount > Vertices.Length - slot.FirstVertex
            )
            {
                return false;
            }

            end += slot.Count;
            for (int i = slot.Start; i < end; i++)
            {
                if (
                    Indices[i] < slot.FirstVertex
                    || Indices[i] >= slot.FirstVertex + slot.VertexCount
                )
                {
                    return false;
                }
            }
        }

        return end == Indices.Length;
    }

    public static bool Finite(Vector3 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
}

public static class FigureLodPolicy
{
    public const int InputLimit = 16 * 1024 * 1024;
    public const int WorkLimit = 128 * 1024 * 1024;
    public const int PopLimit = 2_000_000;
    public const int QueueLimit = 4;
    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(10);

    public static bool Reduce(bool reduced, float distance, float screenHeight) =>
        float.IsFinite(distance)
        && float.IsFinite(screenHeight)
        && screenHeight >= 0f
        && (
            reduced
                ? distance >= 1.8f && screenHeight <= 0.12f
                : distance > 2.2f && screenHeight <= 0.1f
        );
}

internal sealed class FigureWork(CancellationToken cancellation)
{
    private readonly long _deadline =
        System.Diagnostics.Stopwatch.GetTimestamp() + 10 * System.Diagnostics.Stopwatch.Frequency;
    private int _operations;
    private int _pops;

    internal void Tick()
    {
        if (
            (_operations++ & 1023) == 0
            && (
                cancellation.IsCancellationRequested
                || System.Diagnostics.Stopwatch.GetTimestamp() >= _deadline
            )
        )
        {
            throw new OperationCanceledException();
        }
    }

    internal void Pop()
    {
        if (++_pops > FigureLodPolicy.PopLimit)
        {
            throw new OperationCanceledException();
        }

        Tick();
    }
}

public static class FigureIndices
{
    public static int[]? Decode(
        ReadOnlySpan<byte> buffer,
        bool wide,
        int vertices,
        FigureRange[] ranges
    )
    {
        int stride = wide ? 4 : 2;
        int length = 0;
        foreach (FigureRange range in ranges)
        {
            if (
                range.Start < 0
                || range.Count <= 0
                || range.Count % 3 != 0
                || (long)range.Start + range.Count > buffer.Length / stride
                || range.FirstVertex < 0
                || range.VertexCount <= 0
                || (long)range.FirstVertex + range.VertexCount > vertices
                || range.Count > FigureLodPolicy.InputLimit / sizeof(int) - length
            )
            {
                return null;
            }

            length += range.Count;
        }

        var indices = new int[length];
        int written = 0;
        foreach (FigureRange range in ranges)
        {
            int end = range.Start + range.Count;
            for (int i = range.Start; i < end; i++)
            {
                ReadOnlySpan<byte> bytes = buffer.Slice(i * stride, stride);
                long index =
                    (
                        wide
                            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
                            : BinaryPrimitives.ReadUInt16LittleEndian(bytes)
                    ) + (long)range.BaseVertex;
                if (
                    index < range.FirstVertex
                    || index >= (long)range.FirstVertex + range.VertexCount
                )
                {
                    return null;
                }

                indices[written++] = (int)index;
            }
        }

        return indices;
    }
}
