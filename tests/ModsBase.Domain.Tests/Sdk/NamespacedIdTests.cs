using System;
using DojinshiShop.ModsBase.Domain.Sdk;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Sdk;

public sealed class NamespacedIdTests
{
    [Theory]
    [InlineData("modsbase:pricing", "modsbase", "pricing")]
    [InlineData("com.dojinshishop.zeroday:lod-kinds", "com.dojinshishop.zeroday", "lod-kinds")]
    [InlineData("org.example-1:item_01.v2", "org.example-1", "item_01.v2")]
    public void TryParseAcceptsValidAsciiIdentifiers(
        string text,
        string expectedMod,
        string expectedKey
    )
    {
        bool parsed = NamespacedId.TryParse(text, out NamespacedId id);

        Assert.True(parsed);
        Assert.False(id.IsDefault);
        Assert.Equal(expectedMod, id.ModId);
        Assert.Equal(expectedKey, id.Key);
        Assert.Equal(text, id.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-delimiter")]
    [InlineData(":key")]
    [InlineData("mod:")]
    [InlineData("mod:a:b")]
    [InlineData("Mod:key")]
    [InlineData("mod:Key")]
    [InlineData("1mod:key")]
    [InlineData("mod..a:key")]
    [InlineData("mod.:key")]
    [InlineData("mod:key_")]
    [InlineData(" mod:key")]
    [InlineData("mod:key ")]
    public void TryParseRejectsMalformedOrNonCanonicalIdentifiers(string? text)
    {
        bool parsed = NamespacedId.TryParse(text, out NamespacedId id);

        Assert.False(parsed);
        Assert.True(id.IsDefault);
        Assert.Equal(string.Empty, id.ToString());
    }

    [Fact]
    public void ConstructorRejectsInvalidSegmentsAndOrdersOrdinally()
    {
        Assert.Throws<ArgumentException>(() => new NamespacedId("BadMod", "key"));
        Assert.Throws<ArgumentException>(() => new NamespacedId("mod", "BadKey"));

        var first = new NamespacedId("alpha", "a");
        var second = new NamespacedId("alpha", "b");
        var third = new NamespacedId("beta", "a");

        Assert.True(first < second);
        Assert.True(second < third);
        Assert.Equal(first, new NamespacedId("alpha", "a"));
        Assert.NotEqual(first, second);
        Assert.True(default(NamespacedId).IsDefault);
    }
}
