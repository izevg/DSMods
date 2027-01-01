using System;
using System.Linq;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using UnityEngine;
using Xunit;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TapestryLeaseTests
{
    [Fact]
    public void ReleasingACounterRollRestoresItsLodsAndRetiresTheUploadedMesh()
    {
        using var unity = new MeshBindingLodFixture(subMeshes: 2);
        unity.Lods = [new LOD(0.65f, [])];
        unity.Target.LodSlots = [new LOD(0.01f, [])];
        var renderer = new CounterRenderer(unity);
        using var lease = new TapestryLease(renderer, (0.15f, 0.2f, 0.85f, 0.9f));
        Mesh? bound = unity.BoundMesh;
        float rolledDepth = renderer.UploadedDepth;
        float installed = unity.Lods.Single().screenRelativeTransitionHeight;

        lease.Dispose();

        Assert.Same(unity.StagedMesh, bound);
        Assert.Equal(0.044f, rolledDepth);
        Assert.Equal(0.01f, installed);
        Assert.Null(unity.BoundMesh);
        Assert.Equal(0.65f, Assert.Single(unity.Lods).screenRelativeTransitionHeight);
        Assert.Same(unity.StagedMesh, renderer.RetiredMesh);
    }

    private sealed class CounterRenderer(MeshBindingLodFixture unity)
        : ITapestryRenderPort,
            IResourceRetirement<Object>
    {
        internal float UploadedDepth { get; private set; }

        internal Object? RetiredMesh { get; private set; }

        public IDisposable Bind((int U0, int V0, int U1, int V1) frontUv)
        {
            var binding = new ProceduralMeshBinding(this, Stage);
            try
            {
                binding.Swap(RolledTapestryMeshBuilder.Build(frontUv), unity.Target);
                return binding;
            }
            catch
            {
                binding.Dispose();
                throw;
            }
        }

        public void Retire(Object resource)
        {
            RetiredMesh = resource;
            FakeUnityObject.MarkDestroyed(resource);
        }

        private Mesh Stage(MeshGeometryData geometry, IResourceRetirement<Object> retirement)
        {
            if (!ReferenceEquals(this, retirement))
            {
                throw new InvalidOperationException(
                    "The staged mesh must use its owning retirement adapter."
                );
            }
            var (min, max) = geometry.Bounds;
            UploadedDepth = max.Z - min.Z;
            return unity.StagedMesh;
        }
    }
}
