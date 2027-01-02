using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Sdk;

public sealed class ValueSnapshotTests
{
    [Fact]
    public void BinaryBlockCopiesInputBytesDefensively()
    {
        byte[] source = [1, 2, 3, 4];

        var block = new BinaryBlock(source);
        source[0] = 99;

        Assert.Equal(4, block.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, block.Bytes.ToArray());
    }

    [Fact]
    public void DtoSnapshotsIsolateCallerListsFromLaterMutations()
    {
        var tagA = new NamespacedId("game", "tag-a");
        var tagB = new NamespacedId("game", "tag-b");
        var mutableTags = new List<NamespacedId> { tagA };
        var mutableAreas = new List<Area> { new(Vector3.Zero, Vector3.One) };
        var mutableItems = new List<Item> { new(tagA, 0, 2) };
        var mutableValues = new List<NamespacedId> { tagA };

        var product = new ProductSpec(
            new TextRef(tagA, "Title"),
            new TextRef(tagA, "Circle"),
            GoodsFormat.Manga,
            1,
            800,
            400,
            mutableTags,
            2,
            1,
            false,
            tagA,
            tagA
        );
        var floor = new FloorView(tagA, mutableAreas, 5);
        var session = new SessionView(new Handle(1, 1, 1), 1, tagA, mutableItems);
        var option = new OptionSpec(new TextRef(tagA, "Opt"), tagA, mutableValues);

        mutableTags[0] = tagB;
        mutableTags.Add(tagB);
        mutableAreas.Clear();
        mutableItems.Clear();
        mutableValues.Clear();

        Assert.Equal([tagA], product.Tags);
        Assert.Single(floor.KeepOut);
        Assert.Single(session.Basket);
        Assert.Equal([tagA], option.Values);
    }

    [Fact]
    public void ExtendedSdkDtoSnapshotsIsolateCallerListsAndNormalizeStrings()
    {
        var id = new NamespacedId("org.example", "item");
        var handle = new Handle(1, 4, 2);
        var mutableDenoms = new List<int> { 1000, 5000, 10000 };
        var mutableEntries = new List<EntityEntry>
        {
            new(handle, EntityRole.Product, id, new Pose(Vector3.Zero, 0f), true),
        };
        var mutableUpserts = new List<NamespacedId> { id };
        var mutableOffers = new List<OfferItem>
        {
            new(id, id, null, true, false, new TextRef(id, string.Empty)),
        };

        var tillRow = new TillRow(CurrencyKind.Note, mutableDenoms, [new Pose(Vector3.One, 90f)]);
        var entities = new EntitySnapshot(1, 3, mutableEntries);
        var changes = new CatalogChangeSet(id, 1, mutableUpserts, [], true);
        var offerList = new OfferList(id, id, mutableOffers);
        var route = new StoreRoute(id, id, null, null!);

        mutableDenoms[0] = 1;
        mutableEntries.Clear();
        mutableUpserts.Clear();
        mutableOffers.Clear();

        Assert.Equal([1000, 5000, 10000], tillRow.Denominations);
        Assert.Single(entities.Entries);
        Assert.Single(changes.Upserts);
        Assert.Single(offerList.Offers);
        Assert.Equal(string.Empty, route.SiteAddress);
    }

    [Fact]
    public void DtoSnapshotListsExposeIndependentSyncRootInsteadOfBackingArray()
    {
        var order = new TillOrder([1000, 5000]);
        var emptyOrder = new TillOrder([]);

        ICollection denominations = Assert.IsAssignableFrom<ICollection>(order.Denominations);
        ICollection emptyDenominations = Assert.IsAssignableFrom<ICollection>(
            emptyOrder.Denominations
        );

        Assert.NotNull(denominations.SyncRoot);
        Assert.False(denominations.SyncRoot is int[]);
        Assert.False(denominations.SyncRoot is IList);
        Assert.False(denominations.SyncRoot is ICollection);
        Assert.Equal([1000, 5000], order.Denominations);

        Assert.NotNull(emptyDenominations.SyncRoot);
        Assert.False(emptyDenominations.SyncRoot is int[]);
        Assert.False(emptyDenominations.SyncRoot is IList);
        Assert.Empty(emptyOrder.Denominations);
    }

    [Fact]
    public void ValueStructsCompareScalarFieldsByValue()
    {
        var left = new Pose(new Vector3(1f, 2f, 3f), 45f);
        var right = new Pose(new Vector3(1f, 2f, 3f), 45f);
        var pose3A = new Pose3(new Vector3(1f, 2f, 3f), Quaternion.Identity);
        var pose3B = new Pose3(new Vector3(1f, 2f, 3f), Quaternion.Identity);
        var handle = new Handle(Epoch: 2, Slot: 7, Generation: 3);

        Assert.Equal(left, right);
        Assert.Equal(pose3A, pose3B);
        Assert.Equal(new Handle(2, 7, 3), handle);
        Assert.NotEqual(new Handle(2, 7, 4), handle);
    }
}
