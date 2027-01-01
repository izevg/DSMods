using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class StaffPlacementPatch
{
    internal static void Declare(PatchPlan plan)
    {
        plan.Transpile(
            AccessTools.DeclaredMethod(typeof(StaffAgent), nameof(StaffAgent.PutOne)),
            ReplacePut
        );
        plan.Prefix(
            AccessTools.DeclaredMethod(
                typeof(StockBatcher.Batch),
                nameof(StockBatcher.Batch.Forget)
            ),
            StockRebuildPatch.BeforeForget
        );
    }

    private static List<CodeInstruction> ReplacePut(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(StaffPlacementPatch),
            RewritePut
        );

    private static List<CodeInstruction> RewritePut(List<CodeInstruction> body)
    {
        MethodInfo put = AccessTools.DeclaredMethod(typeof(SlotPlacer), nameof(SlotPlacer.Put));
        int index = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(put),
            "staff shelf placement"
        );
        PatchInstructions.InsertBefore(body, index, new CodeInstruction(OpCodes.Ldarg_0));
        body[index + 1].ReplaceWithCall(PutAndObserve);
        return body;
    }

    private static ShelfItem? PutAndObserve(
        Product product,
        ShelfSlot slot,
        float column,
        int depth,
        PlayerHands hands,
        StaffAgent staff
    )
    {
        ShelfItem item = SlotPlacer.Put(product, slot, column, depth, hands);
        if (ProtonPerfModule.CanPatch && item != null && ReferenceEquals(item.slot, slot))
        {
            StockRebuildPatch.RecordStaffPlacement(
                staff,
                slot,
                UnityEngine.Time.realtimeSinceStartupAsDouble
            );
        }

        return item;
    }
}
