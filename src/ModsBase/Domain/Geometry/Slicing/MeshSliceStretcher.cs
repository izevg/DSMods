using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Geometry.Slicing;

/// <summary>
/// Pure piecewise triangle-slicing mesh stretcher operating on a single submesh
/// while detaching shared vertices and preserving all other submeshes bit-for-bit.
/// </summary>
public static class MeshSliceStretcher
{
    private const float PlaneEpsilon = 1e-6f;
    private const float DegenerateAreaSquaredEpsilon = 1e-22f;
    private const float MinBridgeEdgeLengthSquared = 1e-16f;
    private const float ZeroGapEpsilon = 1e-6f;
    private const float PositionQuantizeScale = 10000f;

    [StructLayout(LayoutKind.Auto)]
    private readonly struct SliceVertex
    {
        internal readonly Vector3 Position;
        internal readonly Vector3 Normal;
        internal readonly Vector4 Tangent;
        internal readonly Vector4 Color;
        internal readonly Vector4[]? Uvs;

        internal SliceVertex(
            Vector3 position,
            Vector3 normal,
            Vector4 tangent,
            Vector4 color,
            Vector4[]? uvs
        )
        {
            Position = position;
            Normal = normal;
            Tangent = tangent;
            Color = color;
            Uvs = uvs;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct SliceTriangle(SliceVertex a, SliceVertex b, SliceVertex c)
    {
        internal readonly SliceVertex A = a;
        internal readonly SliceVertex B = b;
        internal readonly SliceVertex C = c;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct BridgeEdge(
        SliceVertex start,
        SliceVertex end,
        Vector4[]? uvSlopePerMeter,
        float spanLeft,
        float spanRight
    )
    {
        internal readonly SliceVertex Start = start;
        internal readonly SliceVertex End = end;
        internal readonly Vector4[]? UvSlopePerMeter = uvSlopePerMeter;
        internal readonly float SpanLeft = spanLeft;
        internal readonly float SpanRight = spanRight;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct PlaneEdgeKey(int y0, int z0, int y1, int z1) : IEquatable<PlaneEdgeKey>
    {
        private readonly int _y0 = y0;
        private readonly int _z0 = z0;
        private readonly int _y1 = y1;
        private readonly int _z1 = z1;

        public bool Equals(PlaneEdgeKey other) =>
            _y0 == other._y0 && _z0 == other._z0 && _y1 == other._y1 && _z1 == other._z1;

        public override bool Equals(object? obj) => obj is PlaneEdgeKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_y0, _z0, _y1, _z1);
    }

    private readonly struct VertexKey : IEquatable<VertexKey>
    {
        private readonly int _hash;
        private readonly Vector3 _position;
        private readonly Vector3 _normal;
        private readonly Vector4 _tangent;
        private readonly Vector4 _color;
        private readonly Vector4[]? _uvs;

        internal VertexKey(SliceVertex vertex)
        {
            _position = vertex.Position;
            _normal = vertex.Normal;
            _tangent = vertex.Tangent;
            _color = vertex.Color;
            _uvs = vertex.Uvs;
            _hash = ComputeHash(vertex);
        }

        public bool Equals(VertexKey other)
        {
            if (
                _hash != other._hash
                || !BitEquals(_position, other._position)
                || !BitEquals(_normal, other._normal)
                || !BitEquals(_tangent, other._tangent)
                || !BitEquals(_color, other._color)
            )
            {
                return false;
            }

            if (_uvs is null)
            {
                return other._uvs is null;
            }

            if (other._uvs is null || _uvs.Length != other._uvs.Length)
            {
                return false;
            }

            for (int i = 0; i < _uvs.Length; i++)
            {
                if (!BitEquals(_uvs[i], other._uvs[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is VertexKey other && Equals(other);

        public override int GetHashCode() => _hash;

        private static int ComputeHash(SliceVertex v)
        {
            var hash = new HashCode();
            hash.Add(BitConverter.SingleToInt32Bits(v.Position.X));
            hash.Add(BitConverter.SingleToInt32Bits(v.Position.Y));
            hash.Add(BitConverter.SingleToInt32Bits(v.Position.Z));
            hash.Add(BitConverter.SingleToInt32Bits(v.Normal.X));
            hash.Add(BitConverter.SingleToInt32Bits(v.Normal.Y));
            hash.Add(BitConverter.SingleToInt32Bits(v.Normal.Z));
            hash.Add(BitConverter.SingleToInt32Bits(v.Tangent.X));
            hash.Add(BitConverter.SingleToInt32Bits(v.Tangent.Y));
            hash.Add(BitConverter.SingleToInt32Bits(v.Tangent.Z));
            hash.Add(BitConverter.SingleToInt32Bits(v.Tangent.W));
            hash.Add(BitConverter.SingleToInt32Bits(v.Color.X));
            hash.Add(BitConverter.SingleToInt32Bits(v.Color.Y));
            hash.Add(BitConverter.SingleToInt32Bits(v.Color.Z));
            hash.Add(BitConverter.SingleToInt32Bits(v.Color.W));
            if (v.Uvs is not null)
            {
                for (int i = 0; i < v.Uvs.Length; i++)
                {
                    hash.Add(BitConverter.SingleToInt32Bits(v.Uvs[i].X));
                    hash.Add(BitConverter.SingleToInt32Bits(v.Uvs[i].Y));
                    hash.Add(BitConverter.SingleToInt32Bits(v.Uvs[i].Z));
                    hash.Add(BitConverter.SingleToInt32Bits(v.Uvs[i].W));
                }
            }

            return hash.ToHashCode();
        }

        private static bool BitEquals(Vector3 a, Vector3 b) =>
            BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
            && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
            && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);

        private static bool BitEquals(Vector4 a, Vector4 b) =>
            BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
            && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
            && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z)
            && BitConverter.SingleToInt32Bits(a.W) == BitConverter.SingleToInt32Bits(b.W);
    }

    public static MeshSliceData Stretch(MeshSliceData source, MeshSliceSpec spec)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (spec is null)
        {
            throw new ArgumentNullException(nameof(spec));
        }

        if (spec.TargetSubmesh >= source.SubmeshCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(spec),
                spec.TargetSubmesh,
                $"Target submesh {spec.TargetSubmesh} exceeds source submesh count {source.SubmeshCount}."
            );
        }

        var builder = new OutputBuilder(source);
        int[][] outputSubmeshes = new int[source.SubmeshCount][];
        CopyPreservedSubmeshes(source, spec.TargetSubmesh, builder, outputSubmeshes);
        outputSubmeshes[spec.TargetSubmesh] = StretchTargetSubmesh(source, spec, builder);
        return builder.Build(outputSubmeshes);
    }

    private static int[] StretchTargetSubmesh(
        MeshSliceData source,
        MeshSliceSpec spec,
        OutputBuilder builder
    )
    {
        List<SliceTriangle> active = ReadTargetTriangles(source, spec.TargetSubmesh);
        var targetIndices = new List<int>(active.Count * 4);
        ReadOnlySpan<float> planes = spec.SlicePlanes;
        ReadOnlySpan<float> shifts = spec.BandShifts;
        int uvCount = source.UvChannels.Count;

        for (int planeIdx = 0; planeIdx < planes.Length; planeIdx++)
        {
            active = ProcessSlicePlane(
                active,
                planes[planeIdx],
                shifts[planeIdx],
                shifts[planeIdx + 1],
                spec.GetPlaneUvRange(planeIdx),
                spec,
                uvCount,
                builder,
                targetIndices
            );
        }

        EmitShiftedTriangles(active, spec.AxisIndex, shifts[^1], builder, targetIndices);
        return targetIndices.ToArray();
    }

    private sealed class PlaneClipContext(int axis, float plane, int uvCount, int capacity)
    {
        internal int Axis { get; } = axis;
        internal float Plane { get; } = plane;
        internal int UvCount { get; } = uvCount;
        internal List<SliceTriangle> LeftTris { get; } = new(capacity);
        internal List<SliceTriangle> RightTris { get; } = new(capacity);
        internal List<BridgeEdge> BridgeEdges { get; } = [];
        internal Dictionary<PlaneEdgeKey, List<BridgeEdge>> LeftPlaneEdges { get; } = [];
        internal Dictionary<PlaneEdgeKey, List<BridgeEdge>> RightPlaneEdges { get; } = [];
    }

    private static List<SliceTriangle> ProcessSlicePlane(
        List<SliceTriangle> active,
        float plane,
        float leftShift,
        float rightShift,
        MeshSliceUvRange planeUvRange,
        MeshSliceSpec spec,
        int uvCount,
        OutputBuilder builder,
        List<int> targetIndices
    )
    {
        var context = new PlaneClipContext(spec.AxisIndex, plane, uvCount, active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            ClipTriangleAtPlane(active[i], context);
        }

        AppendMatchedCoplanarEdges(
            context.LeftPlaneEdges,
            context.RightPlaneEdges,
            context.BridgeEdges
        );
        EmitShiftedTriangles(context.LeftTris, spec.AxisIndex, leftShift, builder, targetIndices);

        float gap = rightShift - leftShift;
        if (gap > ZeroGapEpsilon && context.BridgeEdges.Count > 0)
        {
            int tileCount = ResolvePlaneTileCount(context.BridgeEdges, gap, planeUvRange, spec);
            EmitBridgeStrips(
                context.BridgeEdges,
                spec.AxisIndex,
                leftShift,
                rightShift,
                gap,
                tileCount,
                spec.UvStripInsetFraction,
                planeUvRange,
                uvCount,
                builder,
                targetIndices
            );
        }

        return context.RightTris;
    }

    private static void CopyPreservedSubmeshes(
        MeshSliceData source,
        int targetSubmesh,
        OutputBuilder builder,
        int[][] outputSubmeshes
    )
    {
        bool[] usedByPreserved = new bool[source.VertexCount];
        for (int s = 0; s < source.SubmeshCount; s++)
        {
            if (s == targetSubmesh)
            {
                continue;
            }

            ReadOnlySpan<int> tris = source.SubmeshTriangles(s);
            for (int i = 0; i < tris.Length; i++)
            {
                usedByPreserved[tris[i]] = true;
            }
        }

        int[] remap = new int[source.VertexCount];
        for (int v = 0; v < source.VertexCount; v++)
        {
            if (usedByPreserved[v])
            {
                remap[v] = builder.AddPreservedVertex(source, v);
            }
        }

        for (int s = 0; s < source.SubmeshCount; s++)
        {
            if (s == targetSubmesh)
            {
                continue;
            }

            ReadOnlySpan<int> tris = source.SubmeshTriangles(s);
            int[] remapped = new int[tris.Length];
            for (int i = 0; i < tris.Length; i++)
            {
                remapped[i] = remap[tris[i]];
            }

            outputSubmeshes[s] = remapped;
        }
    }

    private static List<SliceTriangle> ReadTargetTriangles(MeshSliceData source, int targetSubmesh)
    {
        ReadOnlySpan<int> indices = source.SubmeshTriangles(targetSubmesh);
        int uvCount = source.UvChannels.Count;
        var triangles = new List<SliceTriangle>(indices.Length / 3);
        for (int i = 0; i < indices.Length; i += 3)
        {
            triangles.Add(
                new SliceTriangle(
                    ReadVertex(source, indices[i], uvCount),
                    ReadVertex(source, indices[i + 1], uvCount),
                    ReadVertex(source, indices[i + 2], uvCount)
                )
            );
        }

        return triangles;
    }

    private static SliceVertex ReadVertex(MeshSliceData source, int index, int uvCount)
    {
        Vector4[]? uvs = uvCount > 0 ? new Vector4[uvCount] : null;
        for (int c = 0; c < uvCount; c++)
        {
            uvs![c] = source.UvChannels[c].Values[index];
        }

        return new SliceVertex(
            source.Positions[index],
            source.HasNormals ? source.Normals[index] : default,
            source.HasTangents ? source.Tangents[index] : default,
            source.HasColors ? source.Colors[index] : default,
            uvs
        );
    }

    private static void ClipTriangleAtPlane(SliceTriangle triangle, PlaneClipContext ctx)
    {
        float x0 = AxisCoord(triangle.A.Position, ctx.Axis);
        float x1 = AxisCoord(triangle.B.Position, ctx.Axis);
        float x2 = AxisCoord(triangle.C.Position, ctx.Axis);
        int s0 = Classify(x0, ctx.Plane);
        int s1 = Classify(x1, ctx.Plane);
        int s2 = Classify(x2, ctx.Plane);

        if (s0 <= 0 && s1 <= 0 && s2 <= 0)
        {
            AssignNonPositiveTriangle(triangle, s0, s1, s2, ctx);
            return;
        }

        if (s0 >= 0 && s1 >= 0 && s2 >= 0)
        {
            ctx.RightTris.Add(triangle);
            RecordCoplanarEdgeIfAny(triangle, s0, s1, s2, isLeft: false, ctx);
            return;
        }

        float spanLeft = MathF.Max(0f, ctx.Plane - MathF.Min(x0, MathF.Min(x1, x2)));
        float spanRight = MathF.Max(0f, MathF.Max(x0, MathF.Max(x1, x2)) - ctx.Plane);
        if (s0 == 0 || s1 == 0 || s2 == 0)
        {
            SplitWithVertexOnPlane(triangle, s0, s1, s2, spanLeft, spanRight, ctx);
            return;
        }

        SplitAcrossTwoEdges(triangle, s0, s1, s2, spanLeft, spanRight, ctx);
    }

    private static void AssignNonPositiveTriangle(
        SliceTriangle triangle,
        int s0,
        int s1,
        int s2,
        PlaneClipContext ctx
    )
    {
        if (s0 == 0 && s1 == 0 && s2 == 0)
        {
            Vector3 cross = Vector3.Cross(
                triangle.B.Position - triangle.A.Position,
                triangle.C.Position - triangle.A.Position
            );
            if (AxisCoord(cross, ctx.Axis) < 0f)
            {
                ctx.RightTris.Add(triangle);
            }
            else
            {
                ctx.LeftTris.Add(triangle);
            }

            return;
        }

        ctx.LeftTris.Add(triangle);
        RecordCoplanarEdgeIfAny(triangle, s0, s1, s2, isLeft: true, ctx);
    }

    private static void SplitWithVertexOnPlane(
        SliceTriangle triangle,
        int s0,
        int s1,
        int s2,
        float spanLeft,
        float spanRight,
        PlaneClipContext ctx
    )
    {
        (SliceVertex vZero, SliceVertex vNext, SliceVertex vPrev, int sNext) =
            s0 == 0 ? (triangle.A, triangle.B, triangle.C, s1)
            : s1 == 0 ? (triangle.B, triangle.C, triangle.A, s2)
            : (triangle.C, triangle.A, triangle.B, s0);

        SliceVertex snappedZero = SnapToPlane(vZero, ctx.Axis, ctx.Plane);
        SliceVertex cut = InterpolateCanonical(vNext, vPrev, ctx.Axis, ctx.Plane, ctx.UvCount);
        SliceVertex refVertex =
            MathF.Abs(AxisCoord(vNext.Position, ctx.Axis) - ctx.Plane)
            >= MathF.Abs(AxisCoord(vPrev.Position, ctx.Axis) - ctx.Plane)
                ? vNext
                : vPrev;

        if (sNext < 0)
        {
            ctx.LeftTris.Add(new SliceTriangle(snappedZero, vNext, cut));
            ctx.RightTris.Add(new SliceTriangle(snappedZero, cut, vPrev));
            Vector4[]? slope = ComputeUvSlope(snappedZero, cut, refVertex, ctx.Axis, ctx.UvCount);
            ctx.BridgeEdges.Add(new BridgeEdge(snappedZero, cut, slope, spanLeft, spanRight));
        }
        else
        {
            ctx.LeftTris.Add(new SliceTriangle(snappedZero, cut, vPrev));
            ctx.RightTris.Add(new SliceTriangle(snappedZero, vNext, cut));
            Vector4[]? slope = ComputeUvSlope(cut, snappedZero, refVertex, ctx.Axis, ctx.UvCount);
            ctx.BridgeEdges.Add(new BridgeEdge(cut, snappedZero, slope, spanLeft, spanRight));
        }
    }

    private static void SplitAcrossTwoEdges(
        SliceTriangle triangle,
        int s0,
        int s1,
        int s2,
        float spanLeft,
        float spanRight,
        PlaneClipContext ctx
    )
    {
        (SliceVertex lone, SliceVertex b, SliceVertex c, int loneSide) =
            s0 != s1 && s0 != s2 ? (triangle.A, triangle.B, triangle.C, s0)
            : s1 != s0 && s1 != s2 ? (triangle.B, triangle.C, triangle.A, s1)
            : (triangle.C, triangle.A, triangle.B, s2);

        SliceVertex mAb = InterpolateCanonical(lone, b, ctx.Axis, ctx.Plane, ctx.UvCount);
        SliceVertex mAc = InterpolateCanonical(lone, c, ctx.Axis, ctx.Plane, ctx.UvCount);
        var loneTri = new SliceTriangle(lone, mAb, mAc);
        var quadTri1 = new SliceTriangle(mAb, b, c);
        var quadTri2 = new SliceTriangle(mAb, c, mAc);

        if (loneSide < 0)
        {
            ctx.LeftTris.Add(loneTri);
            ctx.RightTris.Add(quadTri1);
            ctx.RightTris.Add(quadTri2);
            Vector4[]? slope = ComputeUvSlope(mAc, mAb, lone, ctx.Axis, ctx.UvCount);
            ctx.BridgeEdges.Add(new BridgeEdge(mAc, mAb, slope, spanLeft, spanRight));
        }
        else
        {
            ctx.LeftTris.Add(quadTri1);
            ctx.LeftTris.Add(quadTri2);
            ctx.RightTris.Add(loneTri);
            Vector4[]? slope = ComputeUvSlope(mAb, mAc, lone, ctx.Axis, ctx.UvCount);
            ctx.BridgeEdges.Add(new BridgeEdge(mAb, mAc, slope, spanLeft, spanRight));
        }
    }

    private static void RecordCoplanarEdgeIfAny(
        SliceTriangle triangle,
        int s0,
        int s1,
        int s2,
        bool isLeft,
        PlaneClipContext ctx
    )
    {
        SliceVertex u;
        SliceVertex v;
        SliceVertex off;
        if (s0 == 0 && s1 == 0 && s2 != 0)
        {
            (u, v, off) = (triangle.A, triangle.B, triangle.C);
        }
        else if (s1 == 0 && s2 == 0 && s0 != 0)
        {
            (u, v, off) = (triangle.B, triangle.C, triangle.A);
        }
        else if (s2 == 0 && s0 == 0 && s1 != 0)
        {
            (u, v, off) = (triangle.C, triangle.A, triangle.B);
        }
        else
        {
            return;
        }

        SliceVertex snappedU = SnapToPlane(u, ctx.Axis, ctx.Plane);
        SliceVertex snappedV = SnapToPlane(v, ctx.Axis, ctx.Plane);
        float dist = MathF.Abs(AxisCoord(off.Position, ctx.Axis) - ctx.Plane);
        SliceVertex first = isLeft ? snappedV : snappedU;
        SliceVertex second = isLeft ? snappedU : snappedV;
        PlaneEdgeKey key = MakePlaneEdgeKey(first.Position, second.Position, ctx.Axis);
        Vector4[]? slope = ComputeUvSlope(first, second, off, ctx.Axis, ctx.UvCount);
        var edge = new BridgeEdge(first, second, slope, isLeft ? dist : 0f, isLeft ? 0f : dist);
        Dictionary<PlaneEdgeKey, List<BridgeEdge>> table = isLeft
            ? ctx.LeftPlaneEdges
            : ctx.RightPlaneEdges;
        if (!table.TryGetValue(key, out List<BridgeEdge>? list))
        {
            list = [];
            table.Add(key, list);
        }

        list.Add(edge);
    }

    private static void AppendMatchedCoplanarEdges(
        Dictionary<PlaneEdgeKey, List<BridgeEdge>> leftPlaneEdges,
        Dictionary<PlaneEdgeKey, List<BridgeEdge>> rightPlaneEdges,
        List<BridgeEdge> bridgeEdges
    )
    {
        foreach (KeyValuePair<PlaneEdgeKey, List<BridgeEdge>> entry in leftPlaneEdges)
        {
            if (!rightPlaneEdges.TryGetValue(entry.Key, out List<BridgeEdge>? rightList))
            {
                continue;
            }

            int pairCount = Math.Min(entry.Value.Count, rightList.Count);
            for (int i = 0; i < pairCount; i++)
            {
                BridgeEdge left = entry.Value[i];
                BridgeEdge right = rightList[i];
                bridgeEdges.Add(
                    new BridgeEdge(
                        left.Start,
                        left.End,
                        left.UvSlopePerMeter ?? right.UvSlopePerMeter,
                        left.SpanLeft,
                        right.SpanRight
                    )
                );
            }
        }
    }

    private static int ResolvePlaneTileCount(
        List<BridgeEdge> edges,
        float gap,
        MeshSliceUvRange planeUvRange,
        MeshSliceSpec spec
    )
    {
        var spans = new List<float>(edges.Count);
        float keep = 1f - spec.UvStripInsetFraction;
        float maxLeft = -planeUvRange.MinOffsetMeters;
        float maxRight = planeUvRange.MaxOffsetMeters;
        for (int i = 0; i < edges.Count; i++)
        {
            float safeLeft = MathF.Min(edges[i].SpanLeft * keep, maxLeft);
            float safeRight = MathF.Min(edges[i].SpanRight * keep, maxRight);
            float safeSpan = 2f * MathF.Max(safeLeft, safeRight);
            if (safeSpan > 1e-4f)
            {
                spans.Add(safeSpan);
            }
        }

        float referenceSpan = spec.MaxBridgeTileWidth;
        if (spans.Count > 0)
        {
            spans.Sort();
            float median = spans[spans.Count / 2];
            referenceSpan = Math.Clamp(median, spec.MinBridgeTileWidth, spec.MaxBridgeTileWidth);
        }

        int tiles = (int)MathF.Ceiling(gap / referenceSpan);
        return Math.Clamp(tiles, 1, spec.MaxBridgeTilesPerPlane);
    }

    private static void EmitBridgeStrips(
        List<BridgeEdge> edges,
        int axis,
        float leftShift,
        float rightShift,
        float gap,
        int tileCount,
        float uvStripInsetFraction,
        MeshSliceUvRange planeUvRange,
        int uvCount,
        OutputBuilder builder,
        List<int> targetIndices
    )
    {
        float tileWidth = gap / tileCount;
        float halfTileWidth = tileWidth * 0.5f;
        float keep = 1f - uvStripInsetFraction;
        float maxLeft = -planeUvRange.MinOffsetMeters;
        float maxRight = planeUvRange.MaxOffsetMeters;

        for (int i = 0; i < edges.Count; i++)
        {
            BridgeEdge edge = edges[i];
            if (
                Vector3.DistanceSquared(edge.Start.Position, edge.End.Position)
                <= MinBridgeEdgeLengthSquared
            )
            {
                continue;
            }

            float safeLeft = MathF.Min(edge.SpanLeft * keep, maxLeft);
            float safeRight = MathF.Min(edge.SpanRight * keep, maxRight);
            float signedMidOffset =
                safeRight >= safeLeft
                    ? MathF.Min(halfTileWidth, safeRight)
                    : -MathF.Min(halfTileWidth, safeLeft);
            EmitBridgeEdgeTiles(
                edge,
                axis,
                leftShift,
                rightShift,
                tileWidth,
                tileCount,
                signedMidOffset,
                uvCount,
                builder,
                targetIndices
            );
        }
    }

    private static void EmitBridgeEdgeTiles(
        BridgeEdge edge,
        int axis,
        float leftShift,
        float rightShift,
        float tileWidth,
        int tileCount,
        float signedMidOffset,
        int uvCount,
        OutputBuilder builder,
        List<int> targetIndices
    )
    {
        for (int tile = 0; tile < tileCount; tile++)
        {
            float x0Shift = leftShift + tile * tileWidth;
            float xMidShift = x0Shift + tileWidth * 0.5f;
            float x1Shift = tile + 1 == tileCount ? rightShift : leftShift + (tile + 1) * tileWidth;
            SliceVertex l0 = ShiftVertex(edge.Start, axis, x0Shift);
            SliceVertex l1 = ShiftVertex(edge.End, axis, x0Shift);
            SliceVertex m0 = OffsetBridgeVertex(
                edge.Start,
                axis,
                xMidShift,
                edge.UvSlopePerMeter,
                signedMidOffset,
                uvCount
            );
            SliceVertex m1 = OffsetBridgeVertex(
                edge.End,
                axis,
                xMidShift,
                edge.UvSlopePerMeter,
                signedMidOffset,
                uvCount
            );
            SliceVertex r0 = ShiftVertex(edge.Start, axis, x1Shift);
            SliceVertex r1 = ShiftVertex(edge.End, axis, x1Shift);
            EmitTriangle(l0, l1, m1, builder, targetIndices);
            EmitTriangle(l0, m1, m0, builder, targetIndices);
            EmitTriangle(m0, m1, r1, builder, targetIndices);
            EmitTriangle(m0, r1, r0, builder, targetIndices);
        }
    }

    private static SliceVertex OffsetBridgeVertex(
        SliceVertex vertex,
        int axis,
        float shift,
        Vector4[]? uvSlope,
        float uvOffsetMeters,
        int uvCount
    )
    {
        if (uvOffsetMeters == 0f)
        {
            return ShiftVertex(vertex, axis, shift);
        }

        Vector3 position = ShiftAlongAxis(vertex.Position, axis, shift);
        Vector4[]? uvs = null;
        if (uvCount > 0 && vertex.Uvs is not null)
        {
            uvs = new Vector4[uvCount];
            for (int c = 0; c < uvCount; c++)
            {
                Vector4 slope = uvSlope is not null ? uvSlope[c] : Vector4.Zero;
                uvs[c] = vertex.Uvs[c] + slope * uvOffsetMeters;
            }
        }

        return new SliceVertex(position, vertex.Normal, vertex.Tangent, vertex.Color, uvs);
    }

    private static void EmitShiftedTriangles(
        List<SliceTriangle> triangles,
        int axis,
        float shift,
        OutputBuilder builder,
        List<int> targetIndices
    )
    {
        for (int i = 0; i < triangles.Count; i++)
        {
            SliceTriangle tri = triangles[i];
            EmitTriangle(
                ShiftVertex(tri.A, axis, shift),
                ShiftVertex(tri.B, axis, shift),
                ShiftVertex(tri.C, axis, shift),
                builder,
                targetIndices
            );
        }
    }

    private static void EmitTriangle(
        SliceVertex a,
        SliceVertex b,
        SliceVertex c,
        OutputBuilder builder,
        List<int> targetIndices
    )
    {
        Vector3 cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
        if (cross.LengthSquared() <= DegenerateAreaSquaredEpsilon)
        {
            return;
        }

        targetIndices.Add(builder.AddOrReuseVertex(a));
        targetIndices.Add(builder.AddOrReuseVertex(b));
        targetIndices.Add(builder.AddOrReuseVertex(c));
    }

    private static Vector4[]? ComputeUvSlope(
        SliceVertex edgeStart,
        SliceVertex edgeEnd,
        SliceVertex reference,
        int axis,
        int uvCount
    )
    {
        if (uvCount == 0 || edgeStart.Uvs is null || edgeEnd.Uvs is null || reference.Uvs is null)
        {
            return null;
        }

        float dx = AxisCoord(reference.Position, axis) - AxisCoord(edgeStart.Position, axis);
        if (MathF.Abs(dx) <= PlaneEpsilon)
        {
            return null;
        }

        Vector3 edgeVec = edgeEnd.Position - edgeStart.Position;
        float edgeLenSq = edgeVec.LengthSquared();
        float along =
            edgeLenSq > MinBridgeEdgeLengthSquared
                ? Vector3.Dot(reference.Position - edgeStart.Position, edgeVec) / edgeLenSq
                : 0f;

        var slopes = new Vector4[uvCount];
        for (int c = 0; c < uvCount; c++)
        {
            Vector4 uvProj = edgeStart.Uvs[c] + (edgeEnd.Uvs[c] - edgeStart.Uvs[c]) * along;
            Vector4 slope = (reference.Uvs[c] - uvProj) / dx;
            slopes[c] = MeshSliceData.IsFinite(slope) ? slope : Vector4.Zero;
        }

        return slopes;
    }

    private static SliceVertex InterpolateCanonical(
        SliceVertex a,
        SliceVertex b,
        int axis,
        float plane,
        int uvCount
    )
    {
        float xa = AxisCoord(a.Position, axis);
        float xb = AxisCoord(b.Position, axis);
        if (xa > xb)
        {
            (a, b) = (b, a);
            (xa, xb) = (xb, xa);
        }

        float denom = xb - xa;
        float t = denom > 1e-12f ? Math.Clamp((plane - xa) / denom, 0f, 1f) : 0.5f;
        Vector3 position = SetAxisCoord(Vector3.Lerp(a.Position, b.Position, t), axis, plane);
        Vector3 normal = NormalizeOrFallback(Vector3.Lerp(a.Normal, b.Normal, t), a.Normal);
        Vector4 tangent = InterpolateTangent(a.Tangent, b.Tangent, t);
        Vector4 color = Vector4.Lerp(a.Color, b.Color, t);

        Vector4[]? uvs = null;
        if (uvCount > 0 && a.Uvs is not null && b.Uvs is not null)
        {
            uvs = new Vector4[uvCount];
            for (int c = 0; c < uvCount; c++)
            {
                uvs[c] = Vector4.Lerp(a.Uvs[c], b.Uvs[c], t);
            }
        }

        return new SliceVertex(position, normal, tangent, color, uvs);
    }

    private static Vector3 NormalizeOrFallback(Vector3 value, Vector3 fallback)
    {
        float lenSq = value.LengthSquared();
        return lenSq > 1e-12f ? value / MathF.Sqrt(lenSq) : fallback;
    }

    private static Vector4 InterpolateTangent(Vector4 a, Vector4 b, float t)
    {
        var xyz = new Vector3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        Vector3 normalized = NormalizeOrFallback(xyz, new Vector3(a.X, a.Y, a.Z));
        float handedness = t < 0.5f ? a.W : b.W;
        return new Vector4(normalized.X, normalized.Y, normalized.Z, handedness);
    }

    private static SliceVertex SnapToPlane(SliceVertex vertex, int axis, float plane) =>
        new(
            SetAxisCoord(vertex.Position, axis, plane),
            vertex.Normal,
            vertex.Tangent,
            vertex.Color,
            vertex.Uvs
        );

    private static SliceVertex ShiftVertex(SliceVertex vertex, int axis, float shift) =>
        new(
            ShiftAlongAxis(vertex.Position, axis, shift),
            vertex.Normal,
            vertex.Tangent,
            vertex.Color,
            vertex.Uvs
        );

    private static int Classify(float coord, float plane)
    {
        float delta = coord - plane;
        return delta < -PlaneEpsilon ? -1
            : delta > PlaneEpsilon ? 1
            : 0;
    }

    private static PlaneEdgeKey MakePlaneEdgeKey(Vector3 a, Vector3 b, int axis)
    {
        (float ay, float az) = CrossPlaneCoords(a, axis);
        (float by, float bz) = CrossPlaneCoords(b, axis);
        return new PlaneEdgeKey(
            (int)MathF.Round(ay * PositionQuantizeScale),
            (int)MathF.Round(az * PositionQuantizeScale),
            (int)MathF.Round(by * PositionQuantizeScale),
            (int)MathF.Round(bz * PositionQuantizeScale)
        );
    }

    private static (float U, float V) CrossPlaneCoords(Vector3 p, int axis) =>
        axis switch
        {
            0 => (p.Y, p.Z),
            1 => (p.X, p.Z),
            _ => (p.X, p.Y),
        };

    public static float AxisCoord(Vector3 p, int axis) =>
        axis switch
        {
            0 => p.X,
            1 => p.Y,
            _ => p.Z,
        };

    private static Vector3 SetAxisCoord(Vector3 p, int axis, float value) =>
        axis switch
        {
            0 => new Vector3(value, p.Y, p.Z),
            1 => new Vector3(p.X, value, p.Z),
            _ => new Vector3(p.X, p.Y, value),
        };

    private static Vector3 ShiftAlongAxis(Vector3 p, int axis, float shift) =>
        axis switch
        {
            0 => new Vector3(p.X + shift, p.Y, p.Z),
            1 => new Vector3(p.X, p.Y + shift, p.Z),
            _ => new Vector3(p.X, p.Y, p.Z + shift),
        };

    private sealed class OutputBuilder
    {
        private readonly bool _hasNormals;
        private readonly bool _hasTangents;
        private readonly bool _hasColors;
        private readonly int[] _uvChannelIds;
        private readonly int[] _uvDimensions;
        private readonly List<Vector3> _positions;
        private readonly List<Vector3>? _normals;
        private readonly List<Vector4>? _tangents;
        private readonly List<Vector4>? _colors;
        private readonly List<Vector4>[] _uvs;
        private readonly Dictionary<VertexKey, int> _slicedDedup = [];

        internal OutputBuilder(MeshSliceData source)
        {
            int cap = source.VertexCount + 512;
            _hasNormals = source.HasNormals;
            _hasTangents = source.HasTangents;
            _hasColors = source.HasColors;
            _positions = new List<Vector3>(cap);
            _normals = _hasNormals ? new List<Vector3>(cap) : null;
            _tangents = _hasTangents ? new List<Vector4>(cap) : null;
            _colors = _hasColors ? new List<Vector4>(cap) : null;

            int uvCount = source.UvChannels.Count;
            _uvChannelIds = new int[uvCount];
            _uvDimensions = new int[uvCount];
            _uvs = new List<Vector4>[uvCount];
            for (int c = 0; c < uvCount; c++)
            {
                _uvChannelIds[c] = source.UvChannels[c].Channel;
                _uvDimensions[c] = source.UvChannels[c].Dimension;
                _uvs[c] = new List<Vector4>(cap);
            }
        }

        internal int AddPreservedVertex(MeshSliceData source, int sourceIndex)
        {
            int index = _positions.Count;
            _positions.Add(source.Positions[sourceIndex]);
            _normals?.Add(source.Normals[sourceIndex]);
            _tangents?.Add(source.Tangents[sourceIndex]);
            _colors?.Add(source.Colors[sourceIndex]);
            for (int c = 0; c < _uvs.Length; c++)
            {
                _uvs[c].Add(source.UvChannels[c].Values[sourceIndex]);
            }

            return index;
        }

        internal int AddOrReuseVertex(SliceVertex vertex)
        {
            var key = new VertexKey(vertex);
            if (_slicedDedup.TryGetValue(key, out int existing))
            {
                return existing;
            }

            int index = _positions.Count;
            _positions.Add(vertex.Position);
            _normals?.Add(vertex.Normal);
            _tangents?.Add(vertex.Tangent);
            _colors?.Add(vertex.Color);
            for (int c = 0; c < _uvs.Length; c++)
            {
                _uvs[c].Add(vertex.Uvs![c]);
            }

            _slicedDedup.Add(key, index);
            return index;
        }

        internal MeshSliceData Build(int[][] submeshes)
        {
            var channels = new MeshUvChannel[_uvs.Length];
            for (int c = 0; c < _uvs.Length; c++)
            {
                channels[c] = new MeshUvChannel(
                    _uvChannelIds[c],
                    _uvDimensions[c],
                    _uvs[c].ToArray()
                );
            }

            return new MeshSliceData(
                _positions.ToArray(),
                _normals?.ToArray(),
                _tangents?.ToArray(),
                _colors?.ToArray(),
                channels,
                submeshes
            );
        }
    }
}
