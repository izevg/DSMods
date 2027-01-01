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

internal static class MopDeliveryChecks
{
    internal static void VerifyPaidMopDelivery(ShopGame shop, DepthGame depth)
    {
        CleanSystem clean = shop.GetComponent<CleanSystem>();
        VerificationAssert.That(clean != null, "CleanSystem missing for paid mop check.");
        FurnitureDef? mopDef = depth.catalog.Get("mop");
        VerificationAssert.That(mopDef != null, "Mop FurnitureDef missing from catalog.");

        List<FixtureRecord> fixtures = depth.data.fixtures;
        const string order1 = "__hs_verify_mop_1__";
        const string order2 = "__hs_verify_mop_2__";
        try
        {
            EnsureLiveMop(clean!, fixtures);
            Mop existingMop = clean!.mop;
            VerifyMopOrdersConservedWhileLive(
                clean,
                mopDef!,
                fixtures,
                order1,
                order2,
                existingMop
            );
            VerifyMopDeliveredOnLoss(clean, fixtures, order1, order2, existingMop);
        }
        finally
        {
            fixtures.RemoveAll(static f =>
                f != null
                && (
                    string.Equals(f.id, order1, StringComparison.Ordinal)
                    || string.Equals(f.id, order2, StringComparison.Ordinal)
                    || string.Equals(f.id, "__hs_verify_mop_seed__", StringComparison.Ordinal)
                )
            );
        }
    }

    private static void EnsureLiveMop(CleanSystem clean, List<FixtureRecord> fixtures)
    {
        if (clean.mop != null)
        {
            return;
        }

        fixtures.Add(
            new FixtureRecord
            {
                id = "__hs_verify_mop_seed__",
                defId = "mop",
                status = FixtureStatus.Boxed,
            }
        );
        clean.DeliverMops();
        VerificationAssert.That(clean.mop != null, "Failed to deliver initial mop.");
    }

    private static void VerifyMopOrdersConservedWhileLive(
        CleanSystem clean,
        FurnitureDef mopDef,
        List<FixtureRecord> fixtures,
        string order1,
        string order2,
        Mop existingMop
    )
    {
        fixtures.Add(
            new FixtureRecord
            {
                id = order1,
                defId = "mop",
                status = FixtureStatus.Boxed,
            }
        );
        fixtures.Add(
            new FixtureRecord
            {
                id = order2,
                defId = "mop",
                status = FixtureStatus.Boxed,
            }
        );
        clean.DeliverMops();

        int remaining = CountVerifyMopOrders(fixtures, order1, order2);
        VerificationAssert.That(
            remaining == 2 && clean.mop == existingMop,
            $"Paid boxed mop orders were not conserved while live mop existed (remaining={remaining})."
        );
        VerificationAssert.That(
            clean.Refuse(mopDef).HasValue,
            "CleanSystem.Refuse allowed ordering a duplicate mop while boxed mops existed."
        );
    }

    private static void VerifyMopDeliveredOnLoss(
        CleanSystem clean,
        List<FixtureRecord> fixtures,
        string order1,
        string order2,
        Mop previousMop
    )
    {
        clean.LoseMop();
        VerificationAssert.That(
            clean.mop != null && clean.mop != previousMop,
            "DeliverMops failed to create a replacement mop from conserved paid orders after LoseMop."
        );

        int remaining = CountVerifyMopOrders(fixtures, order1, order2);
        VerificationAssert.That(
            remaining == 1,
            $"Expected 1 conserved extra paid mop order after delivering 1 of 2, found {remaining}."
        );
    }

    private static int CountVerifyMopOrders(
        List<FixtureRecord> fixtures,
        string order1,
        string order2
    ) =>
        fixtures.Count(f =>
            f != null
            && (
                string.Equals(f.id, order1, StringComparison.Ordinal)
                || string.Equals(f.id, order2, StringComparison.Ordinal)
            )
        );
}
