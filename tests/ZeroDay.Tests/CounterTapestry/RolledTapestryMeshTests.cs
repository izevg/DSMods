using System;
using System.Linq;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.CounterTapestry;

public sealed class RolledTapestryMeshTests
{
    private const float Epsilon = 0.000001f;

    [Fact]
    public void RollRestsFlushAndIncludesBothProtrudingRodStubs()
    {
        var fullFront = RolledTapestrySpec.QuantizeFrontUv(0f, 0f, 1f, 1f);

        MeshGeometryData data = RolledTapestryMeshBuilder.Build(fullFront);

        Vector3 min = data.Positions.ToArray().Aggregate(Vector3.Min);
        Vector3 max = data.Positions.ToArray().Aggregate(Vector3.Max);
        Assert.Equal(new Vector3(-0.022f, -0.010f, -0.044f), min);
        Assert.Equal(new Vector3(0.022f, 0.260f, 0f), max);
        Assert.Equal((min, max), data.Bounds);
    }

    [Theory]
    [InlineData(true, 24 * 2)]
    [InlineData(false, 24 * 8)]
    public void SubmeshContainsValidClockwiseOutwardTriangles(bool cloth, int faceCount)
    {
        var fullFront = RolledTapestrySpec.QuantizeFrontUv(0f, 0f, 1f, 1f);

        MeshGeometryData data = RolledTapestryMeshBuilder.Build(fullFront);

        Vector3[] positions = data.Positions.ToArray();
        Vector3[] normals = data.Normals.ToArray();
        int[] triangles = SelectTriangles(data, cloth);
        Assert.Equal(faceCount * 3, triangles.Length);
        Assert.All(triangles, index => Assert.InRange(index, 0, positions.Length - 1));
        Assert.All(triangles.Chunk(3), face => AssertOutwardWinding(face, positions, normals));
    }

    [Fact]
    public void SideNormalsAreRadialAndCapNormalsAreAxial()
    {
        var fullFront = RolledTapestrySpec.QuantizeFrontUv(0f, 0f, 1f, 1f);

        MeshGeometryData data = RolledTapestryMeshBuilder.Build(fullFront);

        Assert.Equal(data.Positions.Length, data.Normals.Length);
        Assert.All(
            data.Positions.ToArray().Zip(data.Normals.ToArray()),
            vertex => AssertOutwardUnitNormal(vertex.First, vertex.Second)
        );
    }

    [Theory]
    [InlineData(0.15f, 0.2f, 0.85f, 0.9f)]
    [InlineData(0f, 0f, 1f, 1f)]
    public void ClothWrapsTheEntireArtworkRectWithoutSamplingOutsideIt(
        float u0,
        float v0,
        float u1,
        float v1
    )
    {
        var rect = RolledTapestrySpec.QuantizeFrontUv(u0, v0, u1, v1);

        MeshGeometryData data = RolledTapestryMeshBuilder.Build(rect);

        Vector2[] coords = data.Uvs.ToArray();
        Vector2[] cloth = data
            .ClothTriangles.ToArray()
            .Distinct()
            .Select(index => coords[index])
            .ToArray();
        Assert.Equal(data.Positions.Length, coords.Length);
        Assert.All(
            cloth,
            uv =>
            {
                Assert.InRange(uv.X, u0, u1);
                Assert.InRange(uv.Y, v0, v1);
            }
        );
        Assert.Equal(u0, cloth.Min(static uv => uv.X));
        Assert.Equal(u1, cloth.Max(static uv => uv.X));
        Assert.Equal(v0, cloth.Min(static uv => uv.Y));
        Assert.Equal(v1, cloth.Max(static uv => uv.Y));
        Assert.Equal(25, cloth.Select(static uv => uv.X).Distinct().Count());
    }

    [Fact]
    public void ClothArtworkReadsLeftToRightFromOutsideEveryTriangle()
    {
        var rect = RolledTapestrySpec.QuantizeFrontUv(0.15f, 0.2f, 0.85f, 0.9f);

        MeshGeometryData data = RolledTapestryMeshBuilder.Build(rect);

        Vector3[] positions = data.Positions.ToArray();
        Vector3[] normals = data.Normals.ToArray();
        Vector2[] uvs = data.Uvs.ToArray();
        Assert.All(
            data.ClothTriangles.ToArray().Chunk(3),
            face => AssertUnmirroredUv(face, positions, normals, uvs)
        );
    }

    private static int[] SelectTriangles(MeshGeometryData data, bool cloth) =>
        (cloth ? data.ClothTriangles : data.TrimTriangles).ToArray();

    private static void AssertUnmirroredUv(
        int[] triangle,
        Vector3[] positions,
        Vector3[] normals,
        Vector2[] uvs
    )
    {
        (int a, int b, int c) = (triangle[0], triangle[1], triangle[2]);
        Vector2 ab = uvs[b] - uvs[a];
        Vector2 ac = uvs[c] - uvs[a];
        float uvDeterminant = ab.X * ac.Y - ab.Y * ac.X;
        Vector3 outward = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
        // Cross(dP/du, dP/dv) has the same sign as the edge cross scaled by the UV determinant.
        Assert.True(
            Vector3.Dot(normals[a], outward) * uvDeterminant < 0f,
            $"Mirrored or collapsed UVs for triangle ({a}, {b}, {c})."
        );
    }

    private static void AssertOutwardWinding(int[] triangle, Vector3[] positions, Vector3[] normals)
    {
        (int a, int b, int c) = (triangle[0], triangle[1], triangle[2]);
        Vector3 cross = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
        Assert.True(
            Vector3.Dot(cross, normals[a]) > 0f,
            $"Incorrect winding for triangle ({a}, {b}, {c})."
        );
        Assert.True(
            Vector3.Dot(cross, normals[b]) > 0f,
            $"Incorrect winding for triangle ({a}, {b}, {c})."
        );
        Assert.True(
            Vector3.Dot(cross, normals[c]) > 0f,
            $"Incorrect winding for triangle ({a}, {b}, {c})."
        );
    }

    private static void AssertOutwardUnitNormal(Vector3 position, Vector3 normal)
    {
        Assert.InRange(normal.Length(), 1f - Epsilon, 1f + Epsilon);
        Vector3 expected =
            normal.Y == 0f ? Vector3.Normalize(new Vector3(position.X, 0f, position.Z + 0.022f))
            : position.Y <= 0f ? -Vector3.UnitY
            : Vector3.UnitY;
        Assert.InRange(Vector3.Distance(expected, normal), 0f, Epsilon);
    }
}
