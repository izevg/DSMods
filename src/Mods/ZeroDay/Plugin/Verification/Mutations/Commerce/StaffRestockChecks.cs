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

internal static class StaffRestockChecks
{
    internal static IEnumerator VerifyStaffRestockConservation(ShopGame shop, DepthGame depth)
    {
        VerificationAssert.That(
            !string.IsNullOrEmpty(SaveSystem.Dir),
            "Refusing staff persistence check without isolated SaveSystem.Dir."
        );
        CatalogueItem item = FindRestockableItem(shop);
        string productId = item.id;
        int baselineTotal = CountSceneBoxCopies(productId) + CountStaffCarried(depth, productId);

        PerformPartialSourceAbortAndSave(shop, depth, item, baselineTotal);
        yield return ReloadCycleHelper.ReloadViaTitle();

        ShopGame shopAfterPartial = ShopGame.Instance;
        DepthGame depthAfterPartial = DepthGame.Instance;
        VerificationAssert.That(
            shopAfterPartial != null && depthAfterPartial != null,
            "ShopGame or DepthGame missing after partial-abort reload."
        );
        int afterPartialReload =
            CountSceneBoxCopies(productId) + CountStaffCarried(depthAfterPartial!, productId);
        VerificationAssert.That(
            afterPartialReload == baselineTotal + 6
                && CountStaffCarried(depthAfterPartial!, productId) == 0,
            $"Partial-abort stock did not persist across reload ({afterPartialReload} vs {baselineTotal + 6})."
        );

        PerformExhaustedSourceAbortAndSave(
            shopAfterPartial!,
            depthAfterPartial!,
            productId,
            baselineTotal + 6
        );
        yield return ReloadCycleHelper.ReloadViaTitle();

        DepthGame depthAfterExhausted = DepthGame.Instance;
        VerificationAssert.That(
            depthAfterExhausted != null,
            "DepthGame missing after exhausted-abort reload."
        );
        int afterExhaustedReload =
            CountSceneBoxCopies(productId) + CountStaffCarried(depthAfterExhausted!, productId);
        VerificationAssert.That(
            afterExhaustedReload == baselineTotal + 9
                && CountStaffCarried(depthAfterExhausted!, productId) == 0,
            $"Exhausted-abort stock did not persist across reload ({afterExhaustedReload} vs {baselineTotal + 9})."
        );
    }

    private static void PerformPartialSourceAbortAndSave(
        ShopGame shop,
        DepthGame depth,
        CatalogueItem item,
        int baselineTotal
    )
    {
        StaffAgent staff = EnsureRestockStaff(shop, depth, out bool spawnedTempStaff);
        var tempSlotHost = new GameObject("HsVerifyTempSlotPartial");
        ShelfSlot tempSlot = tempSlotHost.AddComponent<ShelfSlot>();
        try
        {
            StockBox sourceBox = shop.world.SpawnBox(
                new BoxContents
                {
                    productId = item.id,
                    count = 2,
                    opened = true,
                    size = BoxPacker.SizeFor(item, 6),
                    adult = item.heat >= 1,
                },
                shop.PlayerPos + Vector3.right * 1.0f,
                Quaternion.identity
            );
            tempSlotHost.SetActive(false);

            VerifyPartialSourceAbort(staff, sourceBox, tempSlot, item.id);
            int liveTotal = CountSceneBoxCopies(item.id) + CountStaffCarried(depth, item.id);
            VerificationAssert.That(
                liveTotal == baselineTotal + 6,
                $"Partial-abort in-memory total mismatch ({liveTotal} vs {baselineTotal + 6})."
            );
        }
        finally
        {
            CleanupTempStaffAndSlot(depth, staff, spawnedTempStaff, tempSlotHost);
        }

        SaveSystem.Save(shop, SaveSystem.MainSlot);
        SaveData saved = SaveSystem.Read(SaveSystem.MainSlot);
        int serializedTotal = SumSavedBoxCopies(saved, item.id);
        VerificationAssert.That(
            serializedTotal == baselineTotal + 6,
            $"Partial-abort serialized box total mismatch ({serializedTotal} vs {baselineTotal + 6})."
        );
    }

    private static void PerformExhaustedSourceAbortAndSave(
        ShopGame shop,
        DepthGame depth,
        string productId,
        int beforeTotal
    )
    {
        StaffAgent staff = EnsureRestockStaff(shop, depth, out bool spawnedTempStaff);
        var tempSlotHost = new GameObject("HsVerifyTempSlotExhausted");
        ShelfSlot tempSlot = tempSlotHost.AddComponent<ShelfSlot>();
        try
        {
            tempSlotHost.SetActive(false);
            staff.task = new RestockTask { productId = productId, qty = 3 };
            staff.carrying = 3;
            staff.fromBox = null;
            staff.fromPos = shop.PlayerPos + Vector3.right * 0.8f;
            staff.hasFrom = true;
            staff.slot = tempSlot;
            staff.rs = StaffAgent.RState.ToSlot;

            staff.Restocker(0.016f);

            VerificationAssert.That(
                staff.carrying == 0 && staff.rs == StaffAgent.RState.Idle && staff.task == null,
                $"Exhausted-abort staff state invalid (carrying={staff.carrying}, rs={staff.rs})."
            );
            int liveTotal = CountSceneBoxCopies(productId) + CountStaffCarried(depth, productId);
            VerificationAssert.That(
                liveTotal == beforeTotal + 3,
                $"Exhausted-abort in-memory total mismatch ({liveTotal} vs {beforeTotal + 3})."
            );
        }
        finally
        {
            CleanupTempStaffAndSlot(depth, staff, spawnedTempStaff, tempSlotHost);
        }

        SaveSystem.Save(shop, SaveSystem.MainSlot);
        SaveData saved = SaveSystem.Read(SaveSystem.MainSlot);
        int serializedTotal = SumSavedBoxCopies(saved, productId);
        VerificationAssert.That(
            serializedTotal == beforeTotal + 3,
            $"Exhausted-abort serialized box total mismatch ({serializedTotal} vs {beforeTotal + 3})."
        );
    }

    private static void CleanupTempStaffAndSlot(
        DepthGame depth,
        StaffAgent staff,
        bool spawnedTempStaff,
        GameObject tempSlotHost
    )
    {
        UnityEngine.Object.DestroyImmediate(tempSlotHost);
        if (spawnedTempStaff && staff != null)
        {
            if (staff.member != null)
            {
                depth.staff?.agents.Remove(staff.member.id);
            }

            UnityEngine.Object.DestroyImmediate(staff.gameObject);
        }
    }

    private static int CountStaffCarried(DepthGame depth, string productId)
    {
        int total = 0;
        if (depth.staff == null)
        {
            return 0;
        }

        foreach (StaffAgent agent in depth.staff.agents.Values)
        {
            if (
                agent != null
                && agent.carrying > 0
                && agent.task != null
                && string.Equals(agent.task.productId, productId, StringComparison.Ordinal)
            )
            {
                total += agent.carrying;
            }
        }

        return total;
    }

    private static int SumSavedBoxCopies(SaveData saved, string productId)
    {
        int total = 0;
        for (int i = 0; i < saved.boxes.Count; i++)
        {
            BoxSave box = saved.boxes[i];
            if (
                box?.contents != null
                && string.Equals(box.contents.productId, productId, StringComparison.Ordinal)
            )
            {
                total += box.contents.count;
            }
        }

        return total;
    }

    private static void VerifyPartialSourceAbort(
        StaffAgent staff,
        StockBox sourceBox,
        ShelfSlot tempSlot,
        string productId
    )
    {
        staff.task = new RestockTask { productId = productId, qty = 4 };
        staff.carrying = 4;
        staff.fromBox = sourceBox;
        staff.fromPos = sourceBox.transform.position;
        staff.hasFrom = true;
        staff.slot = tempSlot;
        staff.rs = StaffAgent.RState.ToSlot;

        staff.Restocker(0.016f);

        VerificationAssert.That(
            staff.carrying == 0,
            $"Staff carrying not zeroed after partial abort ({staff.carrying})."
        );
        VerificationAssert.That(staff.rs == StaffAgent.RState.Idle, "Staff did not return Idle.");
        VerificationAssert.That(staff.task == null, "Staff task was not cleared on abort.");
        VerificationAssert.That(
            sourceBox.contents.count == 6,
            $"Partial source box lost copies ({sourceBox.contents.count} vs 6)."
        );
    }

    private static CatalogueItem FindRestockableItem(ShopGame shop)
    {
        foreach (CatalogueItem item in shop.state.catalogue.Items)
        {
            if (item != null && !string.IsNullOrEmpty(item.id))
            {
                return item;
            }
        }

        throw new InvalidOperationException("No catalogue items available for restock check.");
    }

    private static StaffAgent EnsureRestockStaff(
        ShopGame shop,
        DepthGame depth,
        out bool spawnedTemp
    )
    {
        if (depth.staff != null)
        {
            foreach (StaffAgent existing in depth.staff.agents.Values)
            {
                if (
                    existing != null
                    && existing.Job == StaffJob.Restock
                    && existing.rs == StaffAgent.RState.Idle
                )
                {
                    spawnedTemp = false;
                    return existing;
                }
            }
        }

        var member = new StaffMember
        {
            id = "__hs_verify_staff__",
            nameEn = "VerifyRestocker",
            nameJa = "VerifyRestocker",
            role = StaffJob.Restock,
            stock = 3,
        };
        StaffAgent spawned = StaffAgent.Spawn(depth, member, shop.PlayerPos);
        spawnedTemp = true;
        return spawned;
    }

    private static int CountSceneBoxCopies(string productId)
    {
        int total = 0;
        StockBox[] boxes = UnityEngine.Object.FindObjectsByType<StockBox>(FindObjectsSortMode.None);
        for (int i = 0; i < boxes.Length; i++)
        {
            StockBox box = boxes[i];
            if (
                box != null
                && box.contents != null
                && string.Equals(box.contents.productId, productId, StringComparison.Ordinal)
            )
            {
                total += box.contents.count;
            }
        }

        return total;
    }
}
