using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

public static class FigureCacheFormat
{
    public const int HeaderSize = 75;
    private const uint Magic = 0x444F4C46;
    private const ushort Version = 1;

    public static byte[] GeometryKey(byte[][] sections, FigureLodKind kind)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (byte[] section in sections)
        {
            BinaryPrimitives.WriteInt32LittleEndian(length, section.Length);
            hash.AppendData(length);
            hash.AppendData(section);
        }

        BinaryPrimitives.WriteInt32LittleEndian(length, 2);
        hash.AppendData(length);
        hash.AppendData([1, (byte)kind]);
        return hash.GetHashAndReset();
    }

    public static byte[]? Encode(FigureGeometry geometry, FigureLodKind kind, byte[] key)
    {
        bool visual = kind == FigureLodKind.VisualLod1;
        long length = PayloadLength(
            geometry.Vertices.Length,
            geometry.Indices.Length,
            geometry.Slots.Length,
            visual
        );
        if (
            !KnownKind(kind)
            || key.Length != 32
            || length > FigureLodPolicy.InputLimit
            || !geometry.IsValid(visual)
        )
        {
            return null;
        }

        var bytes = new byte[HeaderSize + (int)length];
        using var file = new MemoryStream(bytes, writable: true);
        using var writer = new BinaryWriter(file);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write((byte)kind);
        writer.Write(key);
        writer.Write((uint)length);
        file.Position = HeaderSize;
        WritePayload(writer, geometry, visual);
        file.Position = HeaderSize - 32;
        writer.Write(Hash(bytes.AsSpan(HeaderSize)));
        return bytes;
    }

    public static FigureGeometry? Decode(byte[] bytes, FigureLodKind kind, byte[] key)
    {
        if (
            !KnownKind(kind)
            || key.Length != 32
            || bytes.Length < HeaderSize + 12
            || bytes.Length > HeaderSize + FigureLodPolicy.InputLimit
        )
        {
            return null;
        }

        ReadOnlySpan<byte> header = bytes.AsSpan(0, HeaderSize);
        if (
            BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic
            || BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4)) != Version
            || header[6] != (byte)kind
            || !header.Slice(7, 32).SequenceEqual(key)
            || BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(39))
                != bytes.Length - HeaderSize
            || !header.Slice(43, 32).SequenceEqual(Hash(bytes.AsSpan(HeaderSize)))
        )
        {
            return null;
        }

        using var file = new MemoryStream(bytes, writable: false);
        file.Position = HeaderSize;
        using var reader = new BinaryReader(file);
        return ReadPayload(reader, kind == FigureLodKind.VisualLod1);
    }

    private static bool KnownKind(FigureLodKind kind) =>
        kind is FigureLodKind.VisualLod1 or FigureLodKind.ShadowProxy;

    private static long PayloadLength(int vertices, int indices, int slots, bool visual) =>
        12L + vertices * (visual ? 48L : 12L) + 4L * indices + 8L * slots;

    private static byte[] Hash(ReadOnlySpan<byte> bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(bytes);
        return hash.GetHashAndReset();
    }

    private static void WritePayload(BinaryWriter writer, FigureGeometry geometry, bool visual)
    {
        writer.Write(geometry.Vertices.Length);
        writer.Write(geometry.Indices.Length);
        writer.Write(geometry.Slots.Length);
        foreach (FigureRange slot in geometry.Slots)
        {
            writer.Write(slot.Start);
            writer.Write(slot.Count);
        }

        foreach (FigureVertex vertex in geometry.Vertices)
        {
            WriteVector(writer, vertex.Position);
            if (visual)
            {
                WriteVector(writer, vertex.Normal);
                writer.Write(vertex.Tangent.X);
                writer.Write(vertex.Tangent.Y);
                writer.Write(vertex.Tangent.Z);
                writer.Write(vertex.Tangent.W);
                writer.Write(vertex.Uv.X);
                writer.Write(vertex.Uv.Y);
            }
        }

        foreach (int index in geometry.Indices)
        {
            writer.Write(index);
        }
    }

    private static FigureGeometry? ReadPayload(BinaryReader reader, bool visual)
    {
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        int slotCount = reader.ReadInt32();
        if (
            vertexCount < 3
            || indexCount < 3
            || slotCount < 1
            || slotCount > indexCount / 3
            || (!visual && slotCount != 1)
            || PayloadLength(vertexCount, indexCount, slotCount, visual)
                != reader.BaseStream.Length - HeaderSize
        )
        {
            return null;
        }

        var slots = new FigureRange[slotCount];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = new(reader.ReadInt32(), reader.ReadInt32(), 0, 0, vertexCount);
        }

        var vertices = new FigureVertex[vertexCount];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = ReadVector(reader);
            vertices[i] = visual
                ? new(
                    p,
                    ReadVector(reader),
                    new(
                        reader.ReadSingle(),
                        reader.ReadSingle(),
                        reader.ReadSingle(),
                        reader.ReadSingle()
                    ),
                    new(reader.ReadSingle(), reader.ReadSingle())
                )
                : new(p, default, default, default);
        }

        var indices = new int[indexCount];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.ReadInt32();
        }

        var geometry = new FigureGeometry(vertices, indices, slots);
        return geometry.IsValid(visual) ? geometry : null;
    }

    private static void WriteVector(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }

    private static Vector3 ReadVector(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
