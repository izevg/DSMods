using System;
using System.Collections.Generic;
using System.IO;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

public sealed class MeshLayoutSnapshot
{
    private readonly FigureMeshLayout _layout;

    private MeshLayoutSnapshot(FigureMeshLayout layout) => _layout = layout;

    public static MeshLayoutSnapshot? Capture(Mesh mesh) =>
        mesh != null && FigureMeshLayout.Read(mesh) is { } layout
            ? new MeshLayoutSnapshot(layout)
            : null;

    public bool Matches(Mesh mesh) => _layout.Matches(mesh);
}

internal sealed class FigureMeshLayout(
    int vertexCount,
    FigureChannel[] channels,
    FigureRange[] slots,
    int streams,
    int[] logicalBytes,
    bool wide,
    Bounds bounds,
    byte[] signature
)
{
    internal int VertexCount { get; } = vertexCount;
    internal IReadOnlyList<FigureChannel> Channels { get; } = channels;
    internal IReadOnlyList<FigureRange> Slots { get; } = slots;
    internal int Streams { get; } = streams;
    internal IReadOnlyList<int> LogicalBytes { get; } = logicalBytes;
    internal bool Wide { get; } = wide;
    internal Bounds Bounds { get; } = bounds;
    internal ReadOnlyMemory<byte> Signature { get; } = signature;

    private static readonly VertexAttribute[] s_attributes =
    [
        VertexAttribute.Position,
        VertexAttribute.Normal,
        VertexAttribute.Tangent,
        VertexAttribute.TexCoord0,
    ];

    internal static FigureMeshLayout? Read(Mesh mesh)
    {
        var attributes = mesh.GetVertexAttributes();
        int streamCount = mesh.vertexBufferCount;
        if (attributes.Length != s_attributes.Length || streamCount is < 1 or > 4)
        {
            return null;
        }

        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(mesh.vertexCount);
        writer.Write(streamCount);
        writer.Write((int)mesh.indexFormat);
        var channels = new FigureChannel[attributes.Length];
        var logicalBytes = new int[streamCount + 1];
        for (int i = 0; i < streamCount; i++)
        {
            long length = (long)mesh.GetVertexBufferStride(i) * mesh.vertexCount;
            if (length <= 0 || length > FigureLodPolicy.InputLimit)
            {
                return null;
            }

            logicalBytes[i] = (int)length;
            writer.Write(logicalBytes[i]);
        }

        foreach (VertexAttributeDescriptor attribute in attributes)
        {
            int slot = Array.IndexOf(s_attributes, attribute.attribute);
            if (
                slot < 0
                || attribute.format
                    is not (VertexAttributeFormat.Float16 or VertexAttributeFormat.Float32)
                || attribute.stream < 0
                || attribute.stream >= streamCount
            )
            {
                return null;
            }

            int offset = mesh.GetVertexAttributeOffset(attribute.attribute);
            int stride = mesh.GetVertexBufferStride(attribute.stream);
            channels[slot] = new(
                attribute.stream,
                offset,
                stride,
                attribute.dimension,
                attribute.format == VertexAttributeFormat.Float16
            );
            writer.Write((int)attribute.attribute);
            writer.Write((int)attribute.format);
            writer.Write(attribute.stream);
            writer.Write(attribute.dimension);
            writer.Write(offset);
        }

        return ReadSlots(mesh, channels, logicalBytes, bytes, writer);
    }

    internal bool Matches(Mesh mesh)
    {
        if (
            mesh == null
            || mesh.isReadable
            || mesh.vertexCount != VertexCount
            || mesh.subMeshCount != Slots.Count
            || mesh.vertexBufferCount != Streams
            || (mesh.indexFormat == IndexFormat.UInt32) != Wide
            || !mesh.bounds.Equals(Bounds)
        )
        {
            return false;
        }

        for (int i = 0; i < Slots.Count; i++)
        {
            SubMeshDescriptor slot = mesh.GetSubMesh(i);
            FigureRange expected = Slots[i];
            if (
                slot.topology != MeshTopology.Triangles
                || slot.indexStart != expected.Start
                || slot.indexCount != expected.Count
                || slot.baseVertex != expected.BaseVertex
                || slot.firstVertex != expected.FirstVertex
                || slot.vertexCount != expected.VertexCount
            )
            {
                return false;
            }
        }

        for (int i = 0; i < Channels.Count; i++)
        {
            FigureChannel channel = Channels[i];
            VertexAttribute attribute = s_attributes[i];
            if (
                !mesh.HasVertexAttribute(attribute)
                || mesh.GetVertexAttributeFormat(attribute)
                    != (
                        channel.Half ? VertexAttributeFormat.Float16 : VertexAttributeFormat.Float32
                    )
                || mesh.GetVertexAttributeDimension(attribute) != channel.Dimension
                || mesh.GetVertexAttributeStream(attribute) != channel.Stream
                || mesh.GetVertexAttributeOffset(attribute) != channel.Offset
                || mesh.GetVertexBufferStride(channel.Stream) != channel.Stride
            )
            {
                return false;
            }
        }

        return true;
    }

    private static FigureMeshLayout? ReadSlots(
        Mesh mesh,
        FigureChannel[] channels,
        int[] logicalBytes,
        MemoryStream bytes,
        BinaryWriter writer
    )
    {
        bool wide = mesh.indexFormat == IndexFormat.UInt32;
        var slots = new FigureRange[mesh.subMeshCount];
        int last = 0;
        long triangles = 0;
        writer.Write(slots.Length);
        for (int i = 0; i < slots.Length; i++)
        {
            SubMeshDescriptor slot = mesh.GetSubMesh(i);
            if (
                slot.topology != MeshTopology.Triangles
                || slot.indexStart < 0
                || slot.indexCount <= 0
                || slot.indexCount % 3 != 0
                || (long)slot.indexStart + slot.indexCount > int.MaxValue / 4
            )
            {
                return null;
            }

            slots[i] = new(
                slot.indexStart,
                slot.indexCount,
                slot.baseVertex,
                slot.firstVertex,
                slot.vertexCount
            );
            last = Math.Max(last, slot.indexStart + slot.indexCount);
            triangles += slot.indexCount / 3;
            writer.Write(slot.indexStart);
            writer.Write(slot.indexCount);
            writer.Write(slot.baseVertex);
            writer.Write(slot.firstVertex);
            writer.Write(slot.vertexCount);
            WriteBounds(writer, slot.bounds);
        }

        if (triangles < 10_000)
        {
            return null;
        }

        logicalBytes[logicalBytes.Length - 1] = last * (wide ? 4 : 2);
        WriteBounds(writer, mesh.bounds);
        return new(
            mesh.vertexCount,
            channels,
            slots,
            mesh.vertexBufferCount,
            logicalBytes,
            wide,
            mesh.bounds,
            bytes.ToArray()
        );
    }

    private static void WriteBounds(BinaryWriter writer, Bounds bounds)
    {
        writer.Write(bounds.center.x);
        writer.Write(bounds.center.y);
        writer.Write(bounds.center.z);
        writer.Write(bounds.extents.x);
        writer.Write(bounds.extents.y);
        writer.Write(bounds.extents.z);
    }
}
