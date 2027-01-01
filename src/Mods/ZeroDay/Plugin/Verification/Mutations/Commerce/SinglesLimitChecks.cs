using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Verification.World;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Tcg;
using UnityEngine;
using GameFloorPlan = Hshop.Game.Depth.FloorPlan;

namespace DojinshiShop.ZeroDay.Verification;

internal static class SinglesLimitChecks
{
    internal static IEnumerator VerifyLoadedPriceySinglesLimit(ShopGame shop)
    {
        VerificationAssert.That(
            !string.IsNullOrEmpty(SaveSystem.Dir),
            "Refusing pricey singles reload check without isolated SaveSystem.Dir."
        );
        string priceyId = FindPriceySingleId(shop);
        SeedPriceySalesAndSave(shop, priceyId, count: 2);
        yield return ReloadCycleHelper.ReloadViaTitle();

        AssertLoadedPriceyState(priceyId, expectedCount: 2, expectOpen: true);

        ShopGame shopAfterTwo = ShopGame.Instance;
        shopAfterTwo.state.sales.Add(
            new SaleRecord
            {
                day = shopAfterTwo.state.Day,
                productId = priceyId,
                price = TcgSingles.PriceyYen + 500,
            }
        );
        SaveSystem.Save(shopAfterTwo, SaveSystem.MainSlot);
        yield return ReloadCycleHelper.ReloadViaTitle();

        AssertLoadedPriceyState(priceyId, expectedCount: 3, expectOpen: false);
        ResetPriceyTestSales(ShopGame.Instance, TcgGame.Instance, priceyId);
    }

    private static void SeedPriceySalesAndSave(ShopGame shop, string priceyId, int count)
    {
        int today = shop.state.Day;
        shop.state.sales.RemoveAll(s =>
            s != null
            && s.day == today
            && TcgSingles.IsSingle(s.productId)
            && TcgSingles.IsPricey(shop.state.Item(s.productId))
        );
        for (int i = 0; i < count; i++)
        {
            shop.state.sales.Add(
                new SaleRecord
                {
                    day = today,
                    productId = priceyId,
                    price = TcgSingles.PriceyYen + 500,
                }
            );
        }

        SaveSystem.Save(shop, SaveSystem.MainSlot);
    }

    private static void AssertLoadedPriceyState(string priceyId, int expectedCount, bool expectOpen)
    {
        ShopGame shop = ShopGame.Instance;
        TcgGame tcg = TcgGame.Instance;
        VerificationAssert.That(
            shop != null && tcg != null,
            $"ShopGame or TcgGame missing after {expectedCount}-sale reload."
        );
        float appeal = shop!.state.catalogue.Get(priceyId).appeal["collector"];
        float expectedAppeal = expectOpen ? TcgSingles.PriceyAppeal["collector"] : 0f;
        VerificationAssert.That(
            tcg!.priceySoldToday == expectedCount && Mathf.Abs(appeal - expectedAppeal) < 0.01f,
            $"Expected priceySoldToday={expectedCount} and appeal={expectedAppeal:F2} (actual count={tcg.priceySoldToday}, appeal={appeal:F3})."
        );
    }

    private static void ResetPriceyTestSales(ShopGame shop, TcgGame tcg, string priceyId)
    {
        shop.state.sales.RemoveAll(s =>
            s != null
            && s.day == shop.state.Day
            && string.Equals(s.productId, priceyId, StringComparison.Ordinal)
        );
        tcg.priceySoldToday = 0;
        TcgSingles.SetPriceyOpen(shop.state.catalogue, true);
        SaveSystem.Save(shop, SaveSystem.MainSlot);
    }

    private static string FindPriceySingleId(ShopGame shop)
    {
        foreach (TcgSet set in TcgSet.LoadShipped())
        {
            foreach (TcgPull pull in set.AllVersions())
            {
                string id = TcgSingles.Id(pull);
                if (TcgSingles.IsPricey(shop.state.Item(id)))
                {
                    return id;
                }
            }
        }

        throw new InvalidOperationException("No shipped pricey TCG single found in catalogue.");
    }
}
