using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class HeldPackPatches
{
    internal static bool Before(TcgGame __instance, ref bool __result)
    {
        Product? pack =
            __instance.game != null && __instance.game.hands != null
                ? OpeningGameCalls.Current.HeldProduct(__instance.game.hands)
                : null;
        if (pack == null || !TcgOpening.IsNativePack(pack.data) || TcgOpening.CanStart)
        {
            return true;
        }

        __result = false;
        return false;
    }

    internal static List<CodeInstruction> WrapDebit(
        IEnumerable<CodeInstruction> instructions,
        ILGenerator generator
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            VisibilityUiModule.Admission,
            typeof(HeldPackPatches),
            body => RewriteDebit(body, generator)
        );

    private static List<CodeInstruction> RewriteDebit(
        List<CodeInstruction> body,
        ILGenerator generator
    )
    {
        var place = AccessTools.DeclaredMethod(
            typeof(PlayerHands),
            nameof(PlayerHands.PlaceHeldAt)
        );
        var setOf = AccessTools.DeclaredMethod(typeof(TcgCatalogue), nameof(TcgCatalogue.SetOf));
        var zero = AccessTools.PropertyGetter(
            typeof(UnityEngine.Vector3),
            nameof(UnityEngine.Vector3.zero)
        );
        var identity = AccessTools.PropertyGetter(
            typeof(UnityEngine.Quaternion),
            nameof(UnityEngine.Quaternion.identity)
        );
        int debit = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(place),
            "held pack debit"
        );
        PatchInstructions.Require(
            debit >= 6
                && body[debit - 6].Calls(setOf)
                && body[debit - 5].opcode == OpCodes.Stloc_2
                && body[debit - 4].opcode == OpCodes.Ldloc_0
                && body[debit - 3].Calls(zero)
                && body[debit - 2].Calls(identity)
                && body[debit - 1].opcode == OpCodes.Ldnull
                && body[debit + 1].opcode == OpCodes.Stloc_3,
            "held pack debit arguments"
        );
        PatchInstructions.RequireStraightLine(body, debit - 4, debit + 1, "held pack debit");
        TcgOpening.InsertRoute(
            body,
            debit - 4,
            generator,
            SelectRoute,
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldloc_0),
            new(OpCodes.Ldloc_1),
            new(OpCodes.Ldloc_2)
        );
        return body;
    }

    private static Func<bool>? SelectRoute(
        TcgGame tcg,
        PlayerHands hands,
        Product pack,
        string? setId
    ) =>
        TcgOpening.SelectRoute(
            tcg,
            setId,
            "stock",
            TcgOpening.IsNativePack(pack.data),
            hands,
            pack
        );
}
