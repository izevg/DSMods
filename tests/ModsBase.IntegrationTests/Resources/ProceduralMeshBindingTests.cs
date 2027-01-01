using System;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;
using NumericsVector2 = System.Numerics.Vector2;
using NumericsVector3 = System.Numerics.Vector3;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources;

public sealed class ProceduralMeshBindingTests
{
    [Fact]
    public void SuccessfulSwapRetiresTheSupersededMeshAfterPublishingTheReplacement()
    {
        Mesh initial = FakeUnityObject.CreateLive<Mesh>();
        Mesh replacement = FakeUnityObject.CreateLive<Mesh>();
        Mesh next = initial;
        Mesh? bound = null;
        var retirement = new ResourceOwnershipTests.RecordingRetirement(_ =>
            Assert.Same(replacement, bound)
        );
        using var binding = new ProceduralMeshBinding(retirement, (_, _) => next);
        binding.Swap(
            Geometry(),
            (mesh, _) =>
            {
                bound = mesh;
                return () => { };
            }
        );
        next = replacement;

        binding.Swap(
            Geometry(),
            (mesh, _) =>
            {
                bound = mesh;
                return () => { };
            }
        );
        Mesh old = (Mesh)Assert.Single(retirement.Retired);

        Assert.Same(replacement, bound);
        Assert.Same(initial, old);
    }

    [Fact]
    public void FailedSwapRestoresThePreviousBindingAndRetiresOnlyTheStagedMesh()
    {
        Mesh previous = FakeUnityObject.CreateLive<Mesh>();
        Mesh staged = FakeUnityObject.CreateLive<Mesh>();
        Mesh bound = previous;
        var retirement = new ResourceOwnershipTests.RecordingRetirement(_ => { });
        using var binding = new ProceduralMeshBinding(retirement, (_, _) => staged);

        var error = Assert.Throws<InvalidOperationException>(() =>
            binding.Swap(
                Geometry(),
                (mesh, rollback) =>
                {
                    rollback.Register(() => bound = previous);
                    bound = mesh;
                    throw new InvalidOperationException("material assignment failed");
                }
            )
        );

        Assert.Equal("material assignment failed", error.Message);
        Assert.Same(previous, bound);
        Assert.Same(staged, Assert.Single(retirement.Retired));
    }

    [Fact]
    public void MeshIsRetiredEvenWhenReleasingItsBindingThrows()
    {
        Mesh mesh = FakeUnityObject.CreateLive<Mesh>();
        var failure = new InvalidOperationException("binding cleanup failed");
        var retirement = new ResourceOwnershipTests.RecordingRetirement(_ => { });
        using var binding = new ProceduralMeshBinding(retirement, (_, _) => mesh);
        binding.Swap(Geometry(), (_, _) => () => throw failure);

        Exception? thrown = Record.Exception(binding.Dispose);

        Assert.Same(mesh, Assert.Single(retirement.Retired));
        var error = Assert.IsType<AggregateException>(thrown);
        Assert.Same(failure, Assert.Single(error.Flatten().InnerExceptions));
    }

    private static MeshGeometryData Geometry() =>
        new(
            [NumericsVector3.Zero, NumericsVector3.UnitX, NumericsVector3.UnitY],
            [NumericsVector3.UnitZ, NumericsVector3.UnitZ, NumericsVector3.UnitZ],
            [NumericsVector2.Zero, NumericsVector2.UnitX, NumericsVector2.UnitY],
            [0, 1, 2],
            [],
            (NumericsVector3.Zero, NumericsVector3.One)
        );
}
