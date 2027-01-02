using System;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Geometry.Slicing;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Geometry.Slicing;

public sealed class MeshSliceStretcherSdkTests
{
    [Fact]
    public void SinglePlaneStretchExpandsTargetSubmeshAndPreservesOtherSubmeshBitExact()
    {
        MeshSliceData source = CreateTwoSubmeshQuadPair();
        var spec = new MeshSliceSpec(
            targetSubmesh: 0,
            axisIndex: 0,
            slicePlanes: [0f],
            bandShifts: [-0.25f, 0.25f],
            planeUvRanges: [new MeshSliceUvRange(-0.5f, 0.5f)]
        );

        MeshSliceData stretched = MeshSliceStretcher.Stretch(source, spec);

        (float minX, float maxX) = AxisSpan(stretched, submesh: 0, axis: 0);
        Assert.Equal(-1.25f, minX, precision: 5);
        Assert.Equal(1.25f, maxX, precision: 5);
        Assert.Equal(0.5f, spec.TotalExpansion, precision: 5);
        AssertSubmeshPreserved(source, stretched, submesh: 1);
    }

    [Fact]
    public void SpecAndUvRangeRejectInvalidBoundaries()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeshSliceUvRange(0.1f, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeshSliceUvRange(-0.5f, -0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new MeshSliceSpec(targetSubmesh: 0, axisIndex: 3, [0f], [0f, 0.1f])
        );
        Assert.Throws<ArgumentException>(() =>
            new MeshSliceSpec(targetSubmesh: 0, axisIndex: 0, [0.2f, 0.2f], [0f, 0.1f, 0.2f])
        );
        Assert.Throws<ArgumentException>(() =>
            new MeshSliceSpec(targetSubmesh: 0, axisIndex: 0, [0f], [0.2f, 0.1f])
        );
    }

    [Fact]
    public void AxisCoordExtractsRequestedCoordinateAxis()
    {
        var point = new Vector3(1.5f, -2.25f, 3.75f);

        Assert.Equal(1.5f, MeshSliceStretcher.AxisCoord(point, 0));
        Assert.Equal(-2.25f, MeshSliceStretcher.AxisCoord(point, 1));
        Assert.Equal(3.75f, MeshSliceStretcher.AxisCoord(point, 2));
    }

    private static MeshSliceData CreateTwoSubmeshQuadPair()
    {
        Vector3[] positions =
        [
            new(-1f, 0f, 0f),
            new(1f, 0f, 0f),
            new(1f, 1f, 0f),
            new(-1f, 1f, 0f),
            new(-0.5f, -1f, 0f),
            new(0.5f, -1f, 0f),
            new(0.5f, 0f, 0f),
            new(-0.5f, 0f, 0f),
        ];
        Vector3[] normals =
        [
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
            Vector3.UnitZ,
        ];
        Vector4[] tangents =
        [
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
            new(1f, 0f, 0f, 1f),
        ];
        Vector4[] uv0 =
        [
            new(0f, 0f, 0f, 0f),
            new(1f, 0f, 0f, 0f),
            new(1f, 1f, 0f, 0f),
            new(0f, 1f, 0f, 0f),
            new(0.25f, 0f, 0f, 0f),
            new(0.75f, 0f, 0f, 0f),
            new(0.75f, 0.5f, 0f, 0f),
            new(0.25f, 0.5f, 0f, 0f),
        ];
        return new MeshSliceData(
            positions,
            normals,
            tangents,
            colors: null,
            [new MeshUvChannel(channel: 0, dimension: 2, uv0)],
            [
                [0, 1, 2, 0, 2, 3],
                [4, 5, 6, 4, 6, 7],
            ]
        );
    }

    private static (float Min, float Max) AxisSpan(MeshSliceData mesh, int submesh, int axis)
    {
        ReadOnlySpan<int> indices = mesh.SubmeshTriangles(submesh);
        float min = float.PositiveInfinity;
        float max = float.NegativeInfinity;
        for (int i = 0; i < indices.Length; i++)
        {
            float coord = MeshSliceStretcher.AxisCoord(mesh.Positions[indices[i]], axis);
            min = MathF.Min(min, coord);
            max = MathF.Max(max, coord);
        }

        return (min, max);
    }

    private static void AssertSubmeshPreserved(
        MeshSliceData expected,
        MeshSliceData actual,
        int submesh
    )
    {
        ReadOnlySpan<int> expectedTris = expected.SubmeshTriangles(submesh);
        ReadOnlySpan<int> actualTris = actual.SubmeshTriangles(submesh);
        Assert.Equal(expectedTris.Length, actualTris.Length);
        for (int i = 0; i < expectedTris.Length; i++)
        {
            Assert.Equal(expected.Positions[expectedTris[i]], actual.Positions[actualTris[i]]);
            Assert.Equal(
                expected.UvChannels[0].Values[expectedTris[i]],
                actual.UvChannels[0].Values[actualTris[i]]
            );
        }
    }
}
