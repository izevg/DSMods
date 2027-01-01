using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.CounterTapestry;

public sealed class RolledTapestrySpecTests
{
    [Theory]
    [InlineData(true, 0.010f, 0.044f)]
    [InlineData(false, 0.008f, 0.008f)]
    [InlineData(false, 0.021f, 0.021f)]
    [InlineData(false, 0.110f, 0.110f)]
    public void StackAdvanceUsesTheRollDiameterOnlyForTapestry(
        bool isTapestry,
        float defaultZ,
        float expected
    )
    {
        float actual = RolledTapestrySpec.CounterStackThickness(isTapestry, defaultZ);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(float.NaN, 0f, 1f, 1f)]
    [InlineData(0f, float.NegativeInfinity, 1f, 1f)]
    [InlineData(0f, 0f, float.PositiveInfinity, 1f)]
    [InlineData(-0.1f, 0f, 1f, 1f)]
    [InlineData(0f, 0f, 1f, 1.1f)]
    [InlineData(0.8f, 0f, 0.1f, 1f)]
    [InlineData(0f, 0.2f, 1f, 0.2f)]
    public void InvalidFrontRectsUseTheEntireTexture(float u0, float v0, float u1, float v1)
    {
        var actual = RolledTapestrySpec.QuantizeFrontUv(u0, v0, u1, v1);

        Assert.Equal((0, 0, 10000, 10000), actual);
    }

    [Theory]
    [InlineData(0.12496f, 0.07499f, 0.79999f, 0.90003f)]
    [InlineData(0.12503f, 0.07504f, 0.80001f, 0.89999f)]
    public void EquivalentFrontRectsShareTheSameCacheKey(float u0, float v0, float u1, float v1)
    {
        var actual = RolledTapestrySpec.QuantizeFrontUv(u0, v0, u1, v1);

        Assert.Equal((1250, 750, 8000, 9000), actual);
    }

    [Fact]
    public void AValidSubStepFrontRectRetainsAUsableUvSpan()
    {
        var actual = RolledTapestrySpec.QuantizeFrontUv(0f, 0.99998f, 0.00002f, 1f);

        Assert.Equal((0, 9999, 1, 10000), actual);
    }
}
