using System;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Resources;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Resources;

public sealed class MeshGeometryDataTests
{
    [Fact]
    public void OwnsGeometryIndependentlyOfSourceArrays()
    {
        Vector3[] positions = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
        int[] triangles = [0, 1, 2];
        var geometry = new MeshGeometryData(
            positions,
            Normals(),
            Uvs(),
            triangles,
            [],
            (Vector3.Zero, Vector3.One)
        );

        positions[0] = Vector3.One;
        triangles[0] = 2;

        Assert.Equal(Vector3.Zero, geometry.Positions[0]);
        Assert.Equal(0, geometry.ClothTriangles[0]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void RejectsVertexIndicesOutsideTheMesh(int index)
    {
        int[] triangles = [0, 1, index];

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Build(triangles));

        Assert.Equal(index, error.ActualValue);
    }

    [Fact]
    public void RejectsIncompleteTriangles()
    {
        int[] triangles = [0, 1];

        var error = Assert.Throws<ArgumentException>(() => Build(triangles));

        Assert.Equal("clothTriangles", error.ParamName);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void RejectsNonfiniteVertexCoordinates(float coordinate)
    {
        Vector3[] positions = [new Vector3(coordinate, 0, 0), Vector3.UnitX, Vector3.UnitY];

        var error = Assert.Throws<ArgumentException>(() =>
            new MeshGeometryData(
                positions,
                Normals(),
                Uvs(),
                [0, 1, 2],
                [],
                (Vector3.Zero, Vector3.One)
            )
        );

        Assert.Equal("positions", error.ParamName);
    }

    [Fact]
    public void RejectsMissingVertexAttributes()
    {
        Vector3[] positions = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

        var error = Assert.Throws<ArgumentException>(() =>
            new MeshGeometryData(positions, [], Uvs(), [0, 1, 2], [], (Vector3.Zero, Vector3.One))
        );

        Assert.Equal("positions", error.ParamName);
    }

    private static MeshGeometryData Build(int[] triangles) =>
        new(
            [Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            Normals(),
            Uvs(),
            triangles,
            [],
            (Vector3.Zero, Vector3.One)
        );

    private static Vector2[] Uvs() => [Vector2.Zero, Vector2.UnitX, Vector2.UnitY];

    private static Vector3[] Normals() => [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ];
}
