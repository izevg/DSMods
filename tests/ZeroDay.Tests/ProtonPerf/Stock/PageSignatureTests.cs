using System;
using System.Text;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.ProtonPerf;

public sealed class PageSignatureTests
{
    [Theory]
    [InlineData("", "", true)]
    [InlineData("", null, false)]
    [InlineData("棚-家具", "棚-家具", true)]
    [InlineData("棚-家具", "棚-家", false)]
    [InlineData("aBc", "abc", false)]
    [InlineData("xbc", "abc", false)]
    [InlineData("abx", "abc", false)]
    public void ComparesExactLengthAndCharacters(string text, string? previous, bool expected)
    {
        var builder = new StringBuilder(text);

        bool matched = PageSignature.ContentEquals(builder, previous);

        Assert.Equal(expected, matched);
    }

    [Fact]
    public void CanCompareAcrossBuilderChunksWithoutAllocating()
    {
        var builder = new StringBuilder(1).Append('x', 2048).Append("家具").Append('y', 2048);
        string previous = builder.ToString();
        _ = PageSignature.ContentEquals(builder, previous);
        long before = GC.GetAllocatedBytesForCurrentThread();

        bool matched = PageSignature.ContentEquals(builder, previous);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(matched);
        Assert.Equal(0, bytes);
    }
}
