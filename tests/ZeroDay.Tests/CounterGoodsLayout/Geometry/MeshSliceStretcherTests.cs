using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Geometry.Slicing;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.Geometry.SyntheticCounterMeshFixture;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.Geometry;

public sealed class MeshSliceStretcherTests
{
    [Fact]
    public void TabletopStretchProducesExactTwoPointZeroZeroZeroEightMeterWidth()
    {
        MeshSliceData source = BuildShippingCounterBody();

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            source,
            axisIndex: 0,
            rightAxisSign: -1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.True(ok, reason);
        Assert.NotNull(stretched);
        (float minX, float maxX) = RegisterTabletopProfile.ComputeSubmeshAxisSpan(stretched!, 0, 0);
        Assert.Equal(-1.0004f, minX, precision: 4);
        Assert.Equal(1.0004f, maxX, precision: 4);
        Assert.Equal(2.0008f, maxX - minX, precision: 4);
    }

    [Fact]
    public void AllThreeCableGrommetsStayExactFiftyEightPointSixMillimeterCirclesAtTargetCenters()
    {
        MeshSliceData source = BuildShippingCounterBody();

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            source,
            axisIndex: 0,
            rightAxisSign: -1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.True(ok, reason);
        AssertGrommetCircle(stretched!, expectedX: 0.895f, expectedY: -0.120f);
        AssertGrommetCircle(stretched!, expectedX: 0.060f, expectedY: 0.030f);
        AssertGrommetCircle(stretched!, expectedX: -0.791f, expectedY: -0.014f);
    }

    [Fact]
    public void PreservedSubmeshesOneThroughFourRemainBitExactIncludingPosters()
    {
        MeshSliceData source = BuildShippingCounterBody();

        MeshSliceData stretched = StretchShipping(source);

        AssertSubmeshBitExact(source, stretched, submeshIndex: 1);
        AssertSubmeshBitExact(source, stretched, submeshIndex: 2);
        AssertSubmeshBitExact(source, stretched, submeshIndex: 3);
        AssertSubmeshBitExact(source, stretched, submeshIndex: 4);
        AssertPosterSize(stretched, submeshIndex: 2, expectedMinX: 0.19f, expectedMaxX: 0.61f);
        AssertPosterSize(stretched, submeshIndex: 3, expectedMinX: -0.61f, expectedMaxX: -0.19f);
    }

    [Fact]
    public void SharedVerticesBetweenTabletopAndCabinetAreDetachedWithoutMutatingCabinet()
    {
        MeshSliceData source = BuildShippingCounterBody(shareBoundaryVerticesWithCabinet: true);

        MeshSliceData stretched = StretchShipping(source);

        AssertSubmeshBitExact(source, stretched, submeshIndex: 1);
        AssertNoSharedVertexIndicesBetween(stretched, submeshA: 0, submeshB: 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlicedTabletopHasValidWindingNormalsTangentsAndBoundedUvs(
        bool subdivideAtMiddleSlicePlane
    )
    {
        MeshSliceData source = BuildShippingCounterBody(
            subdivideAtMiddleSlicePlane: subdivideAtMiddleSlicePlane
        );

        MeshSliceData stretched = StretchShipping(source);

        AssertValidTrianglesAndNormals(stretched, submeshIndex: 0);
        AssertValidTangents(stretched);
        AssertUvInsideOriginalIsland(source, stretched, submeshIndex: 0);
    }

    [Fact]
    public void StretchOutputIsBitDeterministicAcrossRepeatedRuns()
    {
        MeshSliceData source = BuildShippingCounterBody();

        MeshSliceData first = StretchShipping(source);
        MeshSliceData second = StretchShipping(source);

        AssertBitIdenticalMeshes(first, second);
    }

    [Fact]
    public void PositiveRightAxisOrientationMirrorsSliceBandsCleanly()
    {
        MeshSliceData mirrored = MirrorX(BuildShippingCounterBody());

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            mirrored,
            axisIndex: 0,
            rightAxisSign: 1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.True(ok, reason);
        (float minX, float maxX) = RegisterTabletopProfile.ComputeSubmeshAxisSpan(stretched!, 0, 0);
        Assert.Equal(-1.0004f, minX, precision: 4);
        Assert.Equal(1.0004f, maxX, precision: 4);
        AssertGrommetCircle(stretched!, expectedX: -0.895f, expectedY: -0.120f);
        AssertGrommetCircle(stretched!, expectedX: -0.060f, expectedY: 0.030f);
        AssertGrommetCircle(stretched!, expectedX: 0.791f, expectedY: -0.014f);
        AssertValidTrianglesAndNormals(stretched!, submeshIndex: 0);
    }

    [Fact]
    public void WrongAxisSignOrientationIsRejectedBecauseGrommetIntersectsSlicePlane()
    {
        MeshSliceData shipping = BuildShippingCounterBody();

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            shipping,
            axisIndex: 0,
            rightAxisSign: 1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.False(ok);
        Assert.Null(stretched);
        Assert.NotNull(reason);
    }

    [Theory]
    [InlineData(-0.755f)]
    [InlineData(-0.380f)]
    [InlineData(0.790f)]
    public void ProfileRejectsMeshWhenGrommetCrossesAnySlicePlane(float offendingPlaneX)
    {
        MeshSliceData invalid = BuildMeshWithGrommetOnSlicePlane(offendingPlaneX);

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            invalid,
            axisIndex: 0,
            rightAxisSign: -1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.False(ok);
        Assert.Null(stretched);
        Assert.NotNull(reason);
    }

    [Fact]
    public void ProfileRejectsShortCounterTabletopOutsideExpectedWidthRange()
    {
        MeshSliceData shortCounter = BuildShortCounterMesh();

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            shortCounter,
            axisIndex: 0,
            rightAxisSign: -1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.False(ok);
        Assert.Null(stretched);
        Assert.NotNull(reason);
    }

    [Fact]
    public void BridgeStripUvsOnAllThreeCutsStayStrictlyInsideCleanInteriorWithoutOuterTrim()
    {
        MeshSliceData source = BuildShippingCounterBody();

        MeshSliceData stretched = StretchShipping(source);

        // MapU(x) = 0.10 + ((x + 0.82) / 1.64) * 0.80.
        // Bridge 0 [-0.9354, -0.9150] must never sample outward (< -0.755).
        AssertBridgeUvRange(
            stretched,
            bridgeMinX: -0.9354f,
            bridgeMaxX: -0.9150f,
            minAllowedU: MapShippingU(-0.755f),
            maxAllowedU: MapShippingU(-0.690f)
        );
        // Bridge 1 [-0.5400, -0.2350] must stay strictly inside clean interior [-0.540, -0.220].
        AssertBridgeUvRange(
            stretched,
            bridgeMinX: -0.5400f,
            bridgeMaxX: -0.2350f,
            minAllowedU: MapShippingU(-0.540f),
            maxAllowedU: MapShippingU(-0.220f)
        );
        // Bridge 2 [+0.9350, +0.9704] must stay strictly inside [+0.784, +0.790], never entering the +0.7956..+0.820 dark wood trim.
        AssertBridgeUvRange(
            stretched,
            bridgeMinX: 0.9350f,
            bridgeMaxX: 0.9704f,
            minAllowedU: MapShippingU(0.784f),
            maxAllowedU: MapShippingU(0.790f)
        );
    }

    [Fact]
    public void SubMicronBevelEdgesBridgeWatertightlyAcrossAllThreeSlicePlanes()
    {
        MeshSliceData source = BuildMeshWithSubMicronBevelEdges(microBevelCount: 6);

        bool ok = RegisterTabletopProfile.TryStretchTabletop(
            source,
            axisIndex: 0,
            rightAxisSign: -1,
            out MeshSliceData? stretched,
            out string? reason
        );

        Assert.True(ok, reason);
        AssertSubMicronBevelBridgesPresent(stretched!, expectedBevelStrips: 6);
    }

    [Fact]
    public void AllThreeCounterBridgeSeamsHaveExactC0UvContinuity()
    {
        MeshSliceData source = BuildShippingCounterBody();

        MeshSliceData stretched = StretchShipping(source);

        AssertBridgeSeamC0Continuity(stretched, -0.9354f, -0.9150f, MapShippingU(-0.755f));
        AssertBridgeSeamC0Continuity(stretched, -0.5400f, -0.2350f, MapShippingU(-0.380f));
        AssertBridgeSeamC0Continuity(stretched, 0.9350f, 0.9704f, MapShippingU(0.790f));
    }

    [Fact]
    public void DeepMultiSegmentTabletopAndGrommetUnionFindValidatesWithoutCollectionMutation()
    {
        MeshSliceData source = BuildShippingCounterBody(subdivideAtMiddleSlicePlane: true);

        RegisterTabletopProfile.ValidationResult result =
            RegisterTabletopProfile.ValidateSourceMesh(source, axisIndex: 0, rightAxisSign: -1);

        Assert.True(result.IsValid, result.Reason);
    }

    private static MeshSliceData StretchShipping(MeshSliceData source)
    {
        MeshSliceSpec spec = RegisterTabletopProfile.CreateSliceSpec(
            axisIndex: 0,
            rightAxisSign: -1
        );
        return MeshSliceStretcher.Stretch(source, spec);
    }

    private static MeshSliceData MirrorX(MeshSliceData source)
    {
        Vector3[] positions = source
            .Positions.ToArray()
            .Select(static p => new Vector3(-p.X, p.Y, p.Z))
            .ToArray();
        Vector3[] normals = source
            .Normals.ToArray()
            .Select(static n => new Vector3(-n.X, n.Y, n.Z))
            .ToArray();
        Vector4[] tangents = source
            .Tangents.ToArray()
            .Select(static t => new Vector4(-t.X, t.Y, t.Z, -t.W))
            .ToArray();
        int[][] submeshes = new int[source.SubmeshCount][];
        for (int s = 0; s < source.SubmeshCount; s++)
        {
            int[] tris = source.SubmeshTriangles(s).ToArray();
            for (int i = 0; i < tris.Length; i += 3)
            {
                (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            }

            submeshes[s] = tris;
        }

        return new MeshSliceData(
            positions,
            normals,
            tangents,
            source.Colors.ToArray(),
            source.UvChannels.ToArray(),
            submeshes
        );
    }

    private static MeshSliceData BuildShortCounterMesh()
    {
        MeshSliceData full = BuildShippingCounterBody();
        Vector3[] positions = full
            .Positions.ToArray()
            .Select(static p => new Vector3(p.X * 0.6f, p.Y, p.Z))
            .ToArray();
        return new MeshSliceData(
            positions,
            full.Normals.ToArray(),
            full.Tangents.ToArray(),
            full.Colors.ToArray(),
            full.UvChannels.ToArray(),
            Enumerable
                .Range(0, full.SubmeshCount)
                .Select(s => full.SubmeshTriangles(s).ToArray())
                .ToArray()
        );
    }

    private static void AssertGrommetCircle(MeshSliceData mesh, float expectedX, float expectedY)
    {
        var points = new List<Vector3>();
        ReadOnlySpan<int> indices = mesh.SubmeshTriangles(0);
        ReadOnlySpan<Vector3> positions = mesh.Positions;
        var visited = new HashSet<int>();
        for (int i = 0; i < indices.Length; i++)
        {
            int idx = indices[i];
            if (!visited.Add(idx))
            {
                continue;
            }

            Vector3 p = positions[idx];
            if (p.Z > TabletopMaxZ + 0.0005f && MathF.Abs(p.X - expectedX) < 0.05f)
            {
                points.Add(p);
            }
        }

        Assert.True(points.Count >= 16, $"Grommet near x={expectedX} was not found.");
        float minX = points.Min(static p => p.X);
        float maxX = points.Max(static p => p.X);
        float minY = points.Min(static p => p.Y);
        float maxY = points.Max(static p => p.Y);
        float dx = maxX - minX;
        float dy = maxY - minY;
        Assert.InRange(MathF.Abs(dx - dy), 0f, 0.0005f);
        Assert.Equal(GrommetOuterRadius * 2f, dx, precision: 4);
        Assert.Equal(expectedX, (minX + maxX) * 0.5f, precision: 4);
        Assert.Equal(expectedY, (minY + maxY) * 0.5f, precision: 4);
    }

    private static void AssertPosterSize(
        MeshSliceData mesh,
        int submeshIndex,
        float expectedMinX,
        float expectedMaxX
    )
    {
        ReadOnlySpan<int> indices = mesh.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<Vector3> positions = mesh.Positions;
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;
        for (int i = 0; i < indices.Length; i++)
        {
            Vector3 p = positions[indices[i]];
            minX = MathF.Min(minX, p.X);
            maxX = MathF.Max(maxX, p.X);
            minZ = MathF.Min(minZ, p.Z);
            maxZ = MathF.Max(maxZ, p.Z);
        }

        Assert.Equal(expectedMinX, minX, precision: 5);
        Assert.Equal(expectedMaxX, maxX, precision: 5);
        Assert.Equal(0.420f, maxX - minX, precision: 4);
        Assert.Equal(0.594f, maxZ - minZ, precision: 4);
    }

    private static void AssertSubmeshBitExact(
        MeshSliceData original,
        MeshSliceData stretched,
        int submeshIndex
    )
    {
        ReadOnlySpan<int> origTris = original.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<int> newTris = stretched.SubmeshTriangles(submeshIndex);
        Assert.Equal(origTris.Length, newTris.Length);
        for (int i = 0; i < origTris.Length; i++)
        {
            int oi = origTris[i];
            int ni = newTris[i];
            AssertBitEqual(original.Positions[oi], stretched.Positions[ni]);
            AssertBitEqual(original.Normals[oi], stretched.Normals[ni]);
            AssertBitEqual(original.Tangents[oi], stretched.Tangents[ni]);
            AssertBitEqual(original.Colors[oi], stretched.Colors[ni]);
            for (int c = 0; c < original.UvChannels.Count; c++)
            {
                AssertBitEqual(
                    original.UvChannels[c].Values[oi],
                    stretched.UvChannels[c].Values[ni]
                );
            }
        }
    }

    private static void AssertNoSharedVertexIndicesBetween(
        MeshSliceData mesh,
        int submeshA,
        int submeshB
    )
    {
        var setA = new HashSet<int>(mesh.SubmeshTriangles(submeshA).ToArray());
        ReadOnlySpan<int> trisB = mesh.SubmeshTriangles(submeshB);
        for (int i = 0; i < trisB.Length; i++)
        {
            Assert.DoesNotContain(trisB[i], setA);
        }
    }

    private static float MapShippingU(float origX) =>
        0.10f + ((origX - TabletopMinX) / (TabletopMaxX - TabletopMinX)) * 0.80f;

    private static void AssertBridgeUvRange(
        MeshSliceData mesh,
        float bridgeMinX,
        float bridgeMaxX,
        float minAllowedU,
        float maxAllowedU
    )
    {
        ReadOnlySpan<int> tris = mesh.SubmeshTriangles(0);
        ReadOnlySpan<Vector3> pos = mesh.Positions;
        ReadOnlySpan<Vector4> uv0 = mesh.UvChannels[0].Values;
        int checkedBridgeTris = 0;
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = pos[tris[i]];
            Vector3 b = pos[tris[i + 1]];
            Vector3 c = pos[tris[i + 2]];
            float triMinX = MathF.Min(a.X, MathF.Min(b.X, c.X));
            float triMaxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            if (triMinX < bridgeMinX - 1e-4f || triMaxX > bridgeMaxX + 1e-4f)
            {
                continue;
            }

            checkedBridgeTris++;
            Assert.InRange(uv0[tris[i]].X, minAllowedU - 1e-4f, maxAllowedU + 1e-4f);
            Assert.InRange(uv0[tris[i + 1]].X, minAllowedU - 1e-4f, maxAllowedU + 1e-4f);
            Assert.InRange(uv0[tris[i + 2]].X, minAllowedU - 1e-4f, maxAllowedU + 1e-4f);
        }

        Assert.True(
            checkedBridgeTris > 0,
            $"No bridge triangles found in [{bridgeMinX:F4}, {bridgeMaxX:F4}]."
        );
    }

    private static void AssertBridgeSeamC0Continuity(
        MeshSliceData mesh,
        float bridgeMinX,
        float bridgeMaxX,
        float expectedCutU
    )
    {
        ReadOnlySpan<int> tris = mesh.SubmeshTriangles(0);
        ReadOnlySpan<Vector3> pos = mesh.Positions;
        ReadOnlySpan<Vector4> uv0 = mesh.UvChannels[0].Values;
        int leftSeamVerts = 0;
        int rightSeamVerts = 0;
        float maxMidDelta = 0f;
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = pos[tris[i]];
            Vector3 b = pos[tris[i + 1]];
            Vector3 c = pos[tris[i + 2]];
            float triMinX = MathF.Min(a.X, MathF.Min(b.X, c.X));
            float triMaxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            if (triMinX < bridgeMinX - 1e-4f || triMaxX > bridgeMaxX + 1e-4f)
            {
                continue;
            }

            for (int k = 0; k < 3; k++)
            {
                float x = pos[tris[i + k]].X;
                float u = uv0[tris[i + k]].X;
                if (MathF.Abs(x - bridgeMinX) < 1e-4f)
                {
                    leftSeamVerts++;
                    Assert.Equal(expectedCutU, u, precision: 5);
                }
                else if (MathF.Abs(x - bridgeMaxX) < 1e-4f)
                {
                    rightSeamVerts++;
                    Assert.Equal(expectedCutU, u, precision: 5);
                }
                else
                {
                    maxMidDelta = MathF.Max(maxMidDelta, MathF.Abs(u - expectedCutU));
                }
            }
        }

        Assert.True(leftSeamVerts > 0, $"No left seam vertices at x={bridgeMinX:F4}.");
        Assert.True(rightSeamVerts > 0, $"No right seam vertices at x={bridgeMaxX:F4}.");
        Assert.True(
            maxMidDelta > 1e-4f,
            $"Bridge [{bridgeMinX:F4}, {bridgeMaxX:F4}] midpoint UVs collapsed to cut UV."
        );
    }

    private static void AssertSubMicronBevelBridgesPresent(
        MeshSliceData mesh,
        int expectedBevelStrips
    )
    {
        ReadOnlySpan<int> tris = mesh.SubmeshTriangles(0);
        ReadOnlySpan<Vector3> pos = mesh.Positions;
        // Verify every single 0.865 µm bevel strip (rows 0..expectedBevelStrips-1) is bridged
        // watertightly across all three gaps: [-0.9354, -0.9150], [-0.5400, -0.2350], and [0.9350, 0.9704].
        var gap0Span = new Dictionary<int, (float Min, float Max)>();
        var gap1Span = new Dictionary<int, (float Min, float Max)>();
        var gap2Span = new Dictionary<int, (float Min, float Max)>();
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = pos[tris[i]];
            Vector3 b = pos[tris[i + 1]];
            Vector3 c = pos[tris[i + 2]];
            float triMinX = MathF.Min(a.X, MathF.Min(b.X, c.X));
            float triMaxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            float avgY = (a.Y + b.Y + c.Y) / 3f;
            float avgZ = (a.Z + b.Z + c.Z) / 3f;
            int row = (int)MathF.Round((TabletopMaxZ - 0.001f - avgZ) / 0.001f);
            float expectedY = -0.320f + row * 0.002f;
            float expectedZ = TabletopMaxZ - 0.001f - row * 0.001f;
            if (
                row < 0
                || row >= expectedBevelStrips
                || MathF.Abs(avgY - expectedY) > 1e-4f
                || MathF.Abs(avgZ - expectedZ) > 1e-4f
            )
            {
                continue;
            }

            if (triMinX >= -0.9355f && triMaxX <= -0.9149f)
            {
                AccumulateRowSpan(gap0Span, row, triMinX, triMaxX);
            }
            else if (triMinX >= -0.5401f && triMaxX <= -0.2349f)
            {
                AccumulateRowSpan(gap1Span, row, triMinX, triMaxX);
            }
            else if (triMinX >= 0.9349f && triMaxX <= 0.9705f)
            {
                AccumulateRowSpan(gap2Span, row, triMinX, triMaxX);
            }
        }

        AssertAllBevelRowsSpanGap(gap0Span, expectedBevelStrips, -0.9354f, -0.9150f);
        AssertAllBevelRowsSpanGap(gap1Span, expectedBevelStrips, -0.5400f, -0.2350f);
        AssertAllBevelRowsSpanGap(gap2Span, expectedBevelStrips, 0.9350f, 0.9704f);
    }

    private static void AccumulateRowSpan(
        Dictionary<int, (float Min, float Max)> spans,
        int row,
        float triMinX,
        float triMaxX
    )
    {
        spans[row] = spans.TryGetValue(row, out (float Min, float Max) existing)
            ? (MathF.Min(existing.Min, triMinX), MathF.Max(existing.Max, triMaxX))
            : (triMinX, triMaxX);
    }

    private static void AssertAllBevelRowsSpanGap(
        Dictionary<int, (float Min, float Max)> spans,
        int expectedRows,
        float expectedMinX,
        float expectedMaxX
    )
    {
        Assert.Equal(expectedRows, spans.Count);
        for (int row = 0; row < expectedRows; row++)
        {
            (float minX, float maxX) = spans[row];
            Assert.True(minX <= expectedMinX + 2e-4f, $"Row {row} gap start {minX:F4}.");
            Assert.True(maxX >= expectedMaxX - 2e-4f, $"Row {row} gap end {maxX:F4}.");
        }
    }

    private static void AssertValidTrianglesAndNormals(MeshSliceData mesh, int submeshIndex)
    {
        ReadOnlySpan<int> tris = mesh.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<Vector3> pos = mesh.Positions;
        ReadOnlySpan<Vector3> norm = mesh.Normals;
        Assert.True(tris.Length > 0);
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = pos[tris[i]];
            Vector3 b = pos[tris[i + 1]];
            Vector3 c = pos[tris[i + 2]];
            Vector3 cross = Vector3.Cross(b - a, c - a);
            Assert.True(cross.Length() > 1e-8f, $"Degenerate triangle at index {i}.");
            Vector3 avgNormal = norm[tris[i]] + norm[tris[i + 1]] + norm[tris[i + 2]];
            Assert.True(
                Vector3.Dot(cross, avgNormal) > 0f,
                $"Inverted winding at triangle index {i}."
            );
            Assert.InRange(norm[tris[i]].Length(), 0.999f, 1.001f);
            Assert.InRange(norm[tris[i + 1]].Length(), 0.999f, 1.001f);
            Assert.InRange(norm[tris[i + 2]].Length(), 0.999f, 1.001f);
        }
    }

    private static void AssertValidTangents(MeshSliceData mesh)
    {
        ReadOnlySpan<Vector4> tangents = mesh.Tangents;
        for (int i = 0; i < tangents.Length; i++)
        {
            Vector4 t = tangents[i];
            float len = new Vector3(t.X, t.Y, t.Z).Length();
            Assert.InRange(len, 0.999f, 1.001f);
            Assert.True(t.W is 1f or -1f, $"Unexpected tangent handedness {t.W} at vertex {i}.");
        }
    }

    private static void AssertUvInsideOriginalIsland(
        MeshSliceData original,
        MeshSliceData stretched,
        int submeshIndex
    )
    {
        for (int c = 0; c < original.UvChannels.Count; c++)
        {
            (Vector2 minUv, Vector2 maxUv) = ComputeUvBounds(original, submeshIndex, c);
            ReadOnlySpan<int> tris = stretched.SubmeshTriangles(submeshIndex);
            ReadOnlySpan<Vector4> uvs = stretched.UvChannels[c].Values;
            for (int i = 0; i < tris.Length; i++)
            {
                Vector4 uv = uvs[tris[i]];
                Assert.InRange(uv.X, minUv.X - 1e-4f, maxUv.X + 1e-4f);
                Assert.InRange(uv.Y, minUv.Y - 1e-4f, maxUv.Y + 1e-4f);
            }
        }
    }

    private static (Vector2 Min, Vector2 Max) ComputeUvBounds(
        MeshSliceData mesh,
        int submeshIndex,
        int channelIndex
    )
    {
        ReadOnlySpan<int> tris = mesh.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<Vector4> uvs = mesh.UvChannels[channelIndex].Values;
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < tris.Length; i++)
        {
            Vector4 uv = uvs[tris[i]];
            min = new Vector2(MathF.Min(min.X, uv.X), MathF.Min(min.Y, uv.Y));
            max = new Vector2(MathF.Max(max.X, uv.X), MathF.Max(max.Y, uv.Y));
        }

        return (min, max);
    }

    private static void AssertBitIdenticalMeshes(MeshSliceData first, MeshSliceData second)
    {
        Assert.Equal(first.VertexCount, second.VertexCount);
        Assert.Equal(first.SubmeshCount, second.SubmeshCount);
        for (int i = 0; i < first.VertexCount; i++)
        {
            AssertBitEqual(first.Positions[i], second.Positions[i]);
            AssertBitEqual(first.Normals[i], second.Normals[i]);
            AssertBitEqual(first.Tangents[i], second.Tangents[i]);
            AssertBitEqual(first.Colors[i], second.Colors[i]);
        }

        for (int s = 0; s < first.SubmeshCount; s++)
        {
            Assert.Equal(first.SubmeshTriangles(s).ToArray(), second.SubmeshTriangles(s).ToArray());
        }
    }

    private static void AssertBitEqual(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.X),
            BitConverter.SingleToInt32Bits(actual.X)
        );
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.Y),
            BitConverter.SingleToInt32Bits(actual.Y)
        );
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.Z),
            BitConverter.SingleToInt32Bits(actual.Z)
        );
    }

    private static void AssertBitEqual(Vector4 expected, Vector4 actual)
    {
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.X),
            BitConverter.SingleToInt32Bits(actual.X)
        );
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.Y),
            BitConverter.SingleToInt32Bits(actual.Y)
        );
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.Z),
            BitConverter.SingleToInt32Bits(actual.Z)
        );
        Assert.Equal(
            BitConverter.SingleToInt32Bits(expected.W),
            BitConverter.SingleToInt32Bits(actual.W)
        );
    }
}
