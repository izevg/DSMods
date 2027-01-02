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
    public void ValueStructsCompareScalarFieldsByValue()
    {
        var left = new Pose(new Vector3(1f, 2f, 3f), 45f);
        var right = new Pose(new Vector3(1f, 2f, 3f), 45f);
        var handle = new Handle(Epoch: 2, Slot: 7, Generation: 3);

        Assert.Equal(left, right);
        Assert.Equal(new Handle(2, 7, 3), handle);
        Assert.NotEqual(new Handle(2, 7, 4), handle);
    }
}
