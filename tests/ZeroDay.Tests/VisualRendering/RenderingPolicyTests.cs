using DojinshiShop.ZeroDay.Domain.VisualRendering;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisualRendering;

public sealed class RenderingPolicyTests
{
    [Fact]
    public void ShadowCastersRemainOnThroughThePipelineFadeWithoutEnablingOptedOutStock()
    {
        Assert.True(RenderBudgetPolicy.CasterDistance(4f, 18f) > 18f);
        Assert.True(RenderBudgetPolicy.CasterDistance(6f, 18f) > 18f);
        Assert.Equal(32f, RenderBudgetPolicy.CasterDistance(32f, 18f));
        Assert.Equal(0f, RenderBudgetPolicy.CasterDistance(0f, 18f));
        Assert.Equal(-1f, RenderBudgetPolicy.CasterDistance(-1f, 18f));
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
        Assert.Equal(12f, RenderBudgetPolicy.AdditionalShadowDistance(18f));
        Assert.Equal(7f, RenderBudgetPolicy.AdditionalShadowDistance(7f));
    }
}
