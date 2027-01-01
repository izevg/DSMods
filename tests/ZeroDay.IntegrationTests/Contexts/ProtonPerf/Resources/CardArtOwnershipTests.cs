using System;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using Hshop.Game;
using Hshop.Tcg;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CardArtOwnershipTests
{
    [Fact]
    public void BeforeFreeCardArtRejectsNonCurrentShopGameOwner()
    {
        TcgGame? savedTcg = TcgGame.Instance;
        try
        {
            ShopGame currentShop = FakeUnityObject.CreateLive<ShopGame>();
            ShopGame staleShop = FakeUnityObject.CreateLive<ShopGame>();
            TcgGame tcg = FakeUnityObject.CreateLive<TcgGame>();
            tcg.game = staleShop;

            using IDisposable _ = UnityRuntimeStubs.UseShopInstance(currentShop);
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), tcg);

            bool allow = CardArtPatch.BeforeFreeCardArt(tcg);

            Assert.False(allow);
        }
        finally
        {
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }

    [Fact]
    public void BeforeFreeCardArtRejectsDestroyedShopGameOwner()
    {
        TcgGame? savedTcg = TcgGame.Instance;
        try
        {
            ShopGame currentShop = FakeUnityObject.CreateLive<ShopGame>();
            ShopGame destroyedShop = FakeUnityObject.CreateDestroyed<ShopGame>();
            TcgGame tcg = FakeUnityObject.CreateLive<TcgGame>();
            tcg.game = destroyedShop;

            using IDisposable _ = UnityRuntimeStubs.UseShopInstance(currentShop);
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), tcg);

            bool allow = CardArtPatch.BeforeFreeCardArt(tcg);

            Assert.False(allow);
        }
        finally
        {
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }

    [Fact]
    public void BeforeFreeCardArtRejectsNonCurrentTcgGameInstance()
    {
        TcgGame? savedTcg = TcgGame.Instance;
        try
        {
            ShopGame currentShop = FakeUnityObject.CreateLive<ShopGame>();
            TcgGame currentTcg = FakeUnityObject.CreateLive<TcgGame>();
            TcgGame staleTcg = FakeUnityObject.CreateLive<TcgGame>();
            staleTcg.game = currentShop;

            using IDisposable _ = UnityRuntimeStubs.UseShopInstance(currentShop);
            FakeUnityObject.SetStaticProperty(
                typeof(TcgGame),
                nameof(TcgGame.Instance),
                currentTcg
            );

            bool allow = CardArtPatch.BeforeFreeCardArt(staleTcg);

            Assert.False(allow);
        }
        finally
        {
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }

    [Fact]
    public void BeforeFreeCardArtAllowsCurrentTcgWithCurrentShopOwner()
    {
        TcgGame? savedTcg = TcgGame.Instance;
        try
        {
            ShopGame currentShop = FakeUnityObject.CreateLive<ShopGame>();
            TcgGame currentTcg = FakeUnityObject.CreateLive<TcgGame>();
            currentTcg.game = currentShop;

            using IDisposable _ = UnityRuntimeStubs.UseShopInstance(currentShop);
            FakeUnityObject.SetStaticProperty(
                typeof(TcgGame),
                nameof(TcgGame.Instance),
                currentTcg
            );

            bool allow = CardArtPatch.BeforeFreeCardArt(currentTcg);

            Assert.True(allow);
        }
        finally
        {
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }
}
