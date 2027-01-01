using System;
using System.Collections.Generic;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class InteractorPatch
{
    private static readonly MethodInfo Items = AccessTools.DeclaredMethod(
        typeof(SlotPlacer),
        nameof(SlotPlacer.Items),
        [typeof(ShelfSlot)]
    );

    internal static IEnumerable<CodeInstruction> Hook(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(InteractorPatch) + "." + nameof(Hook),
            RewriteHook
        );

    private static List<CodeInstruction> RewriteHook(List<CodeInstruction> code)
    {
        int replaced = 0;
        foreach (CodeInstruction instruction in code)
        {
            if (!instruction.IsCall(Items))
            {
                continue;
            }

            instruction.ReplaceWithCall(ItemsPreservingLookAt);
            replaced++;
        }

        PatchInstructions.Require(replaced == 2, "GameInteract.Hook shelf and price tag counts");
        return code;
    }

    private static List<ShelfItem> ItemsPreservingLookAt(ShelfSlot slot)
    {
        string? productId = GameInteract.LookAtProductId;
        int count = GameInteract.LookAtCount;
        string? name = GameInteract.LookAtName;
        try
        {
            return SlotPlacer.Items(slot);
        }
        finally
        {
            GameInteract.LookAtProductId = productId;
            GameInteract.LookAtCount = count;
            GameInteract.LookAtName = name;
        }
    }
}
