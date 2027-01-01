using System;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.UI.ViewModels;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Verification.World;

internal sealed class ProbeShop
{
    private bool _bootTriggered;
    private float _readyAt = -1;

    internal bool Tick(bool verify)
    {
        ShopGame? shop = ShopGame.Instance;
        if (shop == null)
        {
            TryBoot();
            _readyAt = -1;
            return false;
        }

        var depth = DepthGame.Instance;
        if (
            shop.state == null
            || shop.Booting
            || ShopGame.StockLoading
            || depth == null
            || !depth.attached
        )
            return false;

        if (_readyAt < 0)
        {
            _readyAt = Time.realtimeSinceStartup;
            if (verify)
                Seed(shop);
        }

        return Time.realtimeSinceStartup - _readyAt >= 3.5f;
    }

    private void TryBoot()
    {
        if (
            _bootTriggered
            || UiHub.Nav is not { } nav
            || UiHub.Flow is not { } flow
            || !nav.IsOpen(UiScreen.Title)
        )
            return;
        if (flow.HasSave)
            throw new InvalidOperationException(
                "A fresh isolated run unexpectedly has a saved game."
            );

        _bootTriggered = true;
        flow.NewGame();
    }

    private static void Seed(ShopGame shop)
    {
        if (!shop.state.Owns("2f"))
            shop.state.expansions.Add("2f");
        shop.state.stage = Math.Max(2, shop.state.stage);
        shop.ApplyStage(shop.state.stage);
        shop.GetComponent<CleanSystem>()?.Floors();
        if (!SaveSystem.Exists(SaveSystem.MainSlot))
            SaveSystem.Save(shop, SaveSystem.MainSlot);
    }
}
