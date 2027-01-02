using DojinshiShop.ZeroDay.Domain.VisualRendering;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisualRendering;

public sealed class RenderingPolicyTests
{
    [Fact]
    public void ShadowCastersRemainOnThroughThePipelineFadeWithoutEnablingOptedOutStock()
    {
        Assert.Equal(4f, RenderBudgetPolicy.StockDistance(32f));
        Assert.Equal(6f, RenderBudgetPolicy.SmallCasterDistance(32f));
        Assert.Equal(3f, RenderBudgetPolicy.StockDistance(3f));
        Assert.Equal(5f, RenderBudgetPolicy.SmallCasterDistance(5f));
        Assert.Equal(0f, RenderBudgetPolicy.StockDistance(0f));
        Assert.Equal(-1f, RenderBudgetPolicy.SmallCasterDistance(-1f));
    }

    [Fact]
    public void NightExposureTracksTheShippingPaletteAndWrapsThroughMidnight()
    {
        Assert.Equal(0f, NightSkyPolicy.NightWeight(1075f));
        Assert.Equal(0f, NightSkyPolicy.NightWeight(1142f));
        Assert.Equal(0.5f, NightSkyPolicy.NightWeight(1186f));
        Assert.Equal(1f, NightSkyPolicy.NightWeight(1230f));
        Assert.Equal(1f, NightSkyPolicy.NightWeight(1440f));
        Assert.Equal(0.5f, NightSkyPolicy.NightWeight(296f));
        Assert.Equal(0f, NightSkyPolicy.NightWeight(322f));
        Assert.Equal(0.16f, NightSkyPolicy.Exposure(1f, 1f), precision: 5);
        Assert.Equal(0.08f, NightSkyPolicy.HdriAmount(0.8f, 1f), precision: 5);
        Assert.Equal(0.8f, NightSkyPolicy.HdriAmount(0.8f, 0f));
    }

    [Fact]
    public void IndoorPolicyCapsHighWithoutIncreasingLowerLightingSettings()
    {
        Assert.Equal(
            new IndoorBudget(4096, 6, 4, 8, 8),
            RenderBudgetPolicy.InRoom(new IndoorBudget(8192, 8, -1, 5, 4))
        );
        Assert.Equal(
            new IndoorBudget(2048, 4, 2, 9, 10),
            RenderBudgetPolicy.InRoom(new IndoorBudget(2048, 4, 2, 9, 10))
        );
        Assert.Equal(32f, RenderBudgetPolicy.IndoorShadowDistance(32f, 0f));
        Assert.Equal(24f, RenderBudgetPolicy.IndoorShadowDistance(32f, 0.375f));
        Assert.Equal(16f, RenderBudgetPolicy.IndoorShadowDistance(32f, 0.75f));
        Assert.Equal(12f, RenderBudgetPolicy.IndoorShadowDistance(12f, 1f));
    }
}
