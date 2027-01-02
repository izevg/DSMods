using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

[StructLayout(LayoutKind.Auto)]
public readonly record struct FigureChannel(
    int Stream,
    int Offset,
    int Stride,
    int Dimension,
    bool Half
)
{
    public int Stream { get; } = Stream;
    public int Offset { get; } = Offset;
    public int Stride { get; } = Stride;
    public int Dimension { get; } = Dimension;
    public bool Half { get; } = Half;
}

public static class FigureStreams
{
    public static FigureGeometry? Decode(
        byte[][] streams,
        FigureChannel[] channels,
        FigureRange[] ranges,
        int count,
        bool wide,
        Vector3 boundsMin,
        Vector3 boundsMax,
        CancellationToken cancellation
    )
    {
        if (
            count < 3
            || count > FigureLodPolicy.InputLimit / 48
            || streams.Length < 2
            || channels.Length != 4
        )
        {
            return null;
        }

        if (!ValidateChannels(streams, channels, count))
        {
            return null;
        }

        int[]? indices = FigureIndices.Decode(streams[streams.Length - 1], wide, count, ranges);
        if (indices is null)
        {
            return null;
        }

        var vertices = new FigureVertex[count];
        Vector3 min = new(float.PositiveInfinity);
        Vector3 max = new(float.NegativeInfinity);
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            Vector4 p = Read(streams, channels[0], i, 3);
            Vector4 n = Read(streams, channels[1], i, 3);
            Vector4 t = Read(streams, channels[2], i, 4);
            Vector4 uv = Read(streams, channels[3], i, 2);
            var point = new Vector3(p.X, p.Y, p.Z);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
            vertices[i] = new(point, new(n.X, n.Y, n.Z), t, new(uv.X, uv.Y));
        }

        return Bounded(min, max, boundsMin, boundsMax) ? Finish(vertices, indices, ranges) : null;
    }

    private static bool ValidateChannels(byte[][] streams, FigureChannel[] channels, int count)
    {
        int[] minDimensions = [3, 3, 4, 2];
        int[] maxDimensions = [3, 4, 4, 2];
        for (int i = 0; i < channels.Length; i++)
        {
            FigureChannel channel = channels[i];
            if (channel.Dimension < minDimensions[i] || channel.Dimension > maxDimensions[i])
            {
                return false;
            }

            int size = channel.Dimension * (channel.Half ? 2 : 4);
            if (
                channel.Stream < 0
                || channel.Stream >= streams.Length - 1
                || channel.Offset < 0
                || channel.Stride < size
                || channel.Offset > channel.Stride - size
                || (long)channel.Stride * count > streams[channel.Stream].Length
            )
            {
                return false;
            }
        }

        return true;
    }

    private static FigureGeometry? Finish(
        FigureVertex[] vertices,
        int[] indices,
        FigureRange[] ranges
    )
    {
        var slots = new FigureRange[ranges.Length];
        int offset = 0;
        for (int i = 0; i < ranges.Length; i++)
        {
            FigureRange range = ranges[i];
            slots[i] = new(offset, range.Count, 0, range.FirstVertex, range.VertexCount);
            offset += range.Count;
        }

        var result = new FigureGeometry(vertices, indices, slots);
        return result.IsValid(visual: true) ? result : null;
    }

    private static bool Bounded(Vector3 min, Vector3 max, Vector3 boundsMin, Vector3 boundsMax)
    {
        Vector3 margin = new(0.005f);
        return (max - min).LengthSquared() > 1e-12f
            && Vector3.Min(min, boundsMin - margin) == boundsMin - margin
            && Vector3.Max(max, boundsMax + margin) == boundsMax + margin;
    }

    private static Vector4 Read(byte[][] streams, FigureChannel channel, int vertex, int components)
    {
        int start = vertex * channel.Stride + channel.Offset;
        int size = channel.Half ? 2 : 4;
        ReadOnlySpan<byte> bytes = streams[channel.Stream].AsSpan(start, size * components);
        return new(
            ReadNumber(bytes, channel.Half),
            ReadNumber(bytes.Slice(size), channel.Half),
            components >= 3 ? ReadNumber(bytes.Slice(2 * size), channel.Half) : 0f,
            components == 4 ? ReadNumber(bytes.Slice(3 * size), channel.Half) : 0f
        );
    }

    private static float ReadNumber(ReadOnlySpan<byte> bytes, bool half)
    {
        if (!half)
        {
            return BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
        }

        int value = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        int exponent = (value >> 10) & 31;
        int fraction = value & 1023;
        if (exponent == 31)
        {
            return float.NaN;
        }

        float sign = (value & 32768) == 0 ? 1f : -1f;
        return exponent == 0
            ? sign * (fraction / 16777216f)
            : sign * (1f + fraction / 1024f) * MathF.Pow(2f, exponent - 15);
    }
}
