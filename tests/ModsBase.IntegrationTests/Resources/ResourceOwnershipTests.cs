using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Ownership;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;
using Object = UnityEngine.Object;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources;

public sealed class ResourceOwnershipTests
{
    [Fact]
    public void OwnedAssetIsClearedBeforeRetirementAndBorrowedAssetSurvives()
    {
        var events = new List<string>();
        var retirement = new RecordingRetirement(asset =>
            events.Add(ReferenceEquals(asset, current) ? "bound" : "retired")
        );
        using var owner = new RenderResourceOwner(retirement);
        Mesh owned = FakeUnityObject.CreateLive<Mesh>();
        Mesh borrowed = FakeUnityObject.CreateLive<Mesh>();
        current = owned;
        owner.Own(
            owned,
            _ =>
            {
                current = borrowed;
                events.Add("cleared");
            }
        );

        owner.Dispose();
        owner.Dispose();

        Assert.Same(borrowed, current);
        Assert.Equal(["cleared", "retired"], events);
        Assert.Same(owned, Assert.Single(retirement.Retired));
    }

    private Mesh? current;

    [Fact]
    public void AReentrantRendererLeaseHasItsOwnListAndClearsItOnRelease()
    {
        Renderer renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        using BufferLease<Renderer> outer = RendererBufferPool.Rent();
        outer.Items.Add(renderer);

        using BufferLease<Renderer> inner = RendererBufferPool.Rent();
        List<Renderer> innerItems = inner.Items;
        innerItems.Add(renderer);
        inner.Dispose();

        Assert.NotSame(outer.Items, innerItems);
        Assert.Empty(innerItems);
        Assert.Same(renderer, Assert.Single(outer.Items));
    }

    [Fact]
    public void LookupOfDestroyedOwnerLeavesItsStateForSweepCleanup()
    {
        Renderer owner = FakeUnityObject.CreateLive<MeshRenderer>();
        var table = new WeakOwnerTable<Renderer, string>(UnityObjectGuard.IsLive);
        table.Add(owner, 1, "leased");
        var evicted = new List<string>();
        FakeUnityObject.MarkDestroyed(owner);
        bool found = table.TryGet(owner, 1, out _);

        table.Sweep(evicted.Add);

        Assert.False(found);
        Assert.Equal("leased", Assert.Single(evicted));
    }

    [Fact]
    public void AssetIsRetiredEvenWhenClearingItsBindingThrows()
    {
        Mesh mesh = FakeUnityObject.CreateLive<Mesh>();
        var failure = new InvalidOperationException("binding cleanup failed");
        var retirement = new RecordingRetirement(_ => { });
        using var owner = new RenderResourceOwner(retirement);
        owner.Own(mesh, _ => throw failure);

        Exception? thrown = Record.Exception(owner.Dispose);

        Assert.Same(mesh, Assert.Single(retirement.Retired));
        var error = Assert.IsType<AggregateException>(thrown);
        Assert.Same(failure, Assert.Single(error.InnerExceptions));
    }

    internal sealed class RecordingRetirement(Action<Object> onRetire) : IResourceRetirement<Object>
    {
        internal List<Object> Retired { get; } = [];

        public void Retire(Object resource)
        {
            onRetire(resource);
            Retired.Add(resource);
        }
    }
}
