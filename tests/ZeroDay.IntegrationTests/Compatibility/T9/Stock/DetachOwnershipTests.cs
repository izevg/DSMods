using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class DetachOwnershipTests
{
    [Fact]
    public void DestroyedShelfItemDetachesOnlyItsCapturedMemberAndDirtiesTheOldBatch()
    {
        ShelfSlot old = FakeUnityObject.CreateLive<ShelfSlot>();
        Product product = FakeUnityObject.CreateDestroyed<Product>();
        Product survivor = FakeUnityObject.CreateLive<Product>();
        var batch = new StockBatcher.Batch { slot = old };
        var departing = new StockBatcher.Member { p = product };
        var retained = new StockBatcher.Member { p = survivor };
        batch.byProduct.Add(product, departing);
        batch.byProduct.Add(survivor, retained);
        batch.members.AddRange([departing, retained]);
        StockBatcher.batches.Add(old, batch);
        Transform parent = FakeUnityObject.CreateLive<Transform>();
        Transform child = FakeUnityObject.CreateDestroyed<Transform>();
        var departure = new ScreenPatches.Detach.Departure(
            FakeUnityObject.CreateDestroyed<ShelfItem>(),
            old,
            parent,
            product,
            child,
            batch,
            departing
        );

        try
        {
            Assert.Null(ScreenPatches.Detach.After(departure, null));

            Assert.Same(retained, Assert.Single(batch.members));
            Assert.Same(retained, Assert.Single(batch.byProduct).Value);
            Assert.Contains(batch, StockBatcher.dirty);
        }
        finally
        {
            StockBatcher.dirty.Remove(batch);
            StockBatcher.batches.Remove(old);
        }
    }
}
