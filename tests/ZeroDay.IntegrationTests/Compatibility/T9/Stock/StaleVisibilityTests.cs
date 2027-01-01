using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using Hshop;
using Hshop.Game;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StaleVisibilityTests
{
    [Fact]
    public void OnlyBatchesAlreadyShowingOriginalsCanWaitForRebuild()
    {
        var batch = new StockBatcher.Batch
        {
            merged = true,
            stale = true,
            built = true,
            slot = FakeUnityObject.CreateLive<ShelfSlot>(),
        };
        batch.members.Add(new StockBatcher.Member());
        bool slicing = StockBatcher.SwSlice.On;
        try
        {
            StockBatcher.SwSlice.On = true;

            Assert.False(StockRebuildPatch.CanDebounce(batch));
            batch.merged = false;
            Assert.True(StockRebuildPatch.CanDebounce(batch));
        }
        finally
        {
            StockBatcher.SwSlice.On = slicing;
        }
    }
}
