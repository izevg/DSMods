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

internal static class PromoPackChecks
{
    internal static void VerifyTcgPromoAndHeldPack(ShopGame shop)
    {
        TcgGame tcg = TcgGame.Instance;
        VerificationAssert.That(tcg != null, "TcgGame.Instance is null.");
        TcgSet? firstSet = TcgSet.LoadShipped().FirstOrDefault();
        VerificationAssert.That(firstSet != null, "No shipped TCG sets found.");
        string setId = firstSet!.id;
        TcgCollection col = tcg!.collection;

        VerifyPromoSuccess(shop, tcg, col, setId);
        VerifyPromoInvalidSet(tcg, col);
        VerifyPromoInvalidCamera(shop, tcg, col, setId);
        VerifyPromoChangedThrowsAfterCredit(shop, tcg, col, setId);
        VerifyHeldPackPaths(shop, tcg, col, firstSet!);
    }

    private static void VerifyPromoSuccess(
        ShopGame shop,
        TcgGame tcg,
        TcgCollection col,
        string setId
    )
    {
        int promoBefore = col.Promo(setId);
        int openedBefore = col.packsOpened;
        col.GivePromo(setId, 1);
        try
        {
            bool ok = tcg.OpenPromo(setId);
            VerificationAssert.That(ok, "OpenPromo valid path returned false.");
            VerificationAssert.That(
                col.packsOpened == openedBefore + 1,
                $"OpenPromo did not increment packsOpened ({col.packsOpened} vs {openedBefore + 1})."
            );
            VerificationAssert.That(
                col.Promo(setId) == promoBefore,
                $"OpenPromo refunded consumed promo on success ({col.Promo(setId)} vs {promoBefore})."
            );
        }
        finally
        {
            CleanupPackOpening(shop);
        }
    }

    private static void VerifyPromoInvalidSet(TcgGame tcg, TcgCollection col)
    {
        const string badSet = "__hs_missing_set__";
        int promoBefore = col.Promo(badSet);
        int openedBefore = col.packsOpened;
        col.GivePromo(badSet, 1);
        try
        {
            bool ok = tcg.OpenPromo(badSet);
            VerificationAssert.That(!ok, "OpenPromo unexpectedly succeeded on invalid set.");
            VerificationAssert.That(
                col.packsOpened == openedBefore,
                "packsOpened changed on failure."
            );
            VerificationAssert.That(
                col.Promo(badSet) == promoBefore + 1,
                "OpenPromo did not refund invalid set promo."
            );
        }
        finally
        {
            col.TakePromo(badSet);
        }
    }

    private static void VerifyPromoInvalidCamera(
        ShopGame shop,
        TcgGame tcg,
        TcgCollection col,
        string setId
    )
    {
        int promoBefore = col.Promo(setId);
        int openedBefore = col.packsOpened;
        col.GivePromo(setId, 1);
        Camera savedCam = shop.cam;
        try
        {
            shop.cam = null;
            bool ok = tcg.OpenPromo(setId);
            VerificationAssert.That(!ok, "OpenPromo unexpectedly succeeded without camera.");
            VerificationAssert.That(
                col.packsOpened == openedBefore,
                "packsOpened changed without cam."
            );
            VerificationAssert.That(
                col.Promo(setId) == promoBefore + 1,
                "OpenPromo did not refund promo when camera was missing."
            );
        }
        finally
        {
            shop.cam = savedCam;
            col.TakePromo(setId);
        }
    }

    private static void VerifyPromoChangedThrowsAfterCredit(
        ShopGame shop,
        TcgGame tcg,
        TcgCollection col,
        string setId
    )
    {
        int promoBefore = col.Promo(setId);
        int openedBefore = col.packsOpened;
        col.GivePromo(setId, 1);
        bool threw = false;
        void ThrowOnChanged() => throw new InvalidOperationException("verify-changed-throw");
        tcg.Changed += ThrowOnChanged;
        try
        {
            try
            {
                tcg.OpenPromo(setId);
            }
            catch (InvalidOperationException ex)
                when (string.Equals(ex.Message, "verify-changed-throw", StringComparison.Ordinal))
            {
                threw = true;
            }

            VerificationAssert.That(threw, "Expected Changed exception to propagate.");
            VerificationAssert.That(
                col.packsOpened == openedBefore + 1,
                "packsOpened was not credited before Changed threw."
            );
            VerificationAssert.That(
                col.Promo(setId) == promoBefore,
                $"Promo was refunded after credit when Changed threw ({col.Promo(setId)} vs {promoBefore})."
            );
        }
        finally
        {
            tcg.Changed -= ThrowOnChanged;
            CleanupPackOpening(shop);
        }
    }

    private static void VerifyHeldPackPaths(
        ShopGame shop,
        TcgGame tcg,
        TcgCollection col,
        TcgSet set
    )
    {
        string packId = TcgCatalogue.PackId(set);
        Product pack = shop.world.SpawnProduct(packId, shop.PlayerPos, Quaternion.identity);
        VerificationAssert.That(pack != null, $"Failed to spawn TCG pack {packId}.");
        Camera savedCam = shop.cam;
        int openedBefore = col.packsOpened;
        try
        {
            if (shop.hands.Held != null)
            {
                shop.hands.Drop();
            }

            VerificationAssert.That(shop.hands.Pickup(pack), "PlayerHands failed to pick up pack.");
            shop.cam = null;
            bool failedOpen = tcg.OpenHeldPack();
            VerificationAssert.That(!failedOpen, "OpenHeldPack succeeded with null camera.");
            VerificationAssert.That(
                shop.hands.HeldProduct == pack,
                "OpenHeldPack consumed pack even though StartOpening failed."
            );

            shop.cam = savedCam;
            bool ok = tcg.OpenHeldPack();
            VerificationAssert.That(ok, "OpenHeldPack failed with valid camera.");
            VerificationAssert.That(
                col.packsOpened == openedBefore + 1,
                "OpenHeldPack did not increment packsOpened."
            );
            VerificationAssert.That(
                shop.hands.HeldProduct == null,
                "OpenHeldPack did not consume held pack on success."
            );
        }
        finally
        {
            shop.cam = savedCam;
            CleanupPackOpening(shop);
            if (pack != null)
            {
                UnityEngine.Object.Destroy(pack.gameObject);
            }
        }
    }

    private static void CleanupPackOpening(ShopGame shop)
    {
        TcgPackOpening active = TcgPackOpening.Active;
        if (active != null)
        {
            UnityEngine.Object.DestroyImmediate(active.gameObject);
        }

        if (shop != null)
        {
            shop.SetModal(false);
        }
    }
}
