using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class PromoCreditPatches
{
    [ThreadStatic]
    private static OpeningCall? s_dispatch;

    internal sealed record Dispatch(OpeningCall? Previous);

    internal static bool Before(string setId, ref bool __result)
    {
        if (!TcgOpening.IsShippedSet(setId) || TcgOpening.CanStart)
        {
            return true;
        }

        __result = false;
        return false;
    }

    [SuppressMessage(
        "Maintainability",
        "CA1508",
        Justification = "The caller sets a thread-local record before nested Harmony dispatch."
    )]
    internal static bool BeforeStart(out Dispatch __state, ref bool __result)
    {
        __state = new Dispatch(s_dispatch);
        s_dispatch = null;
        if (TcgOpening.Current is not { } current)
        {
            return true;
        }

        if (!current.Enter())
        {
            __result = false;
            return false;
        }

        s_dispatch = current;
        return true;
    }

    internal static void BeforeBuild(TcgPackOpening __instance) =>
        s_dispatch?.TrackBuild(__instance);

    internal static void AfterBuild(TcgPackOpening __instance, bool __runOriginal)
    {
        if (__runOriginal)
        {
            s_dispatch?.CompleteBuild(__instance);
        }
    }

    internal static void AfterStart(Dispatch? __state)
    {
        if (__state is not null)
        {
            s_dispatch = __state.Previous;
        }
    }

    internal static List<CodeInstruction> WrapDebit(
        IEnumerable<CodeInstruction> instructions,
        ILGenerator generator
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            VisibilityUiModule.Admission,
            nameof(WrapDebit),
            body => RewriteDebit(body, generator)
        );

    private static List<CodeInstruction> RewriteDebit(
        List<CodeInstruction> body,
        ILGenerator generator
    )
    {
        MethodInfo take = AccessTools.DeclaredMethod(
            typeof(TcgCollection),
            nameof(TcgCollection.TakePromo)
        );
        FieldInfo collection = AccessTools.DeclaredField(
            typeof(TcgGame),
            nameof(TcgGame.collection)
        );
        int debit = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(take),
            "promo pack debit"
        );
        PatchInstructions.Require(
            debit >= 3
                && body[debit - 3].opcode == OpCodes.Ldarg_0
                && body[debit - 2].LoadsField(collection)
                && body[debit - 1].opcode == OpCodes.Ldarg_1
                && body[debit + 1].opcode.FlowControl == FlowControl.Cond_Branch,
            "promo pack debit arguments"
        );
        PatchInstructions.RequireStraightLine(body, debit - 3, debit, "promo pack debit");
        TcgOpening.InsertRoute(
            body,
            debit - 3,
            generator,
            SelectRoute,
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldarg_1)
        );
        return body;
    }

    private static Func<bool>? SelectRoute(TcgGame tcg, string? setId) =>
        TcgOpening.SelectRoute(tcg, setId, "promo", TcgOpening.IsShippedSet(setId));

    internal static List<CodeInstruction> WrapAddPulls(
        IEnumerable<CodeInstruction> instructions,
        ILGenerator generator
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            VisibilityUiModule.Admission,
            nameof(WrapAddPulls),
            body => RewriteCredit(body, generator)
        );

    private static List<CodeInstruction> RewriteCredit(
        List<CodeInstruction> body,
        ILGenerator generator
    )
    {
        int credit = FindConfirmedCredit(body, out int opening);
        RewriteOpeningUi(body, opening);
        body[credit].ReplaceWithCall(AddConfirmedPulls);
        Label proceed = generator.DefineLabel();
        var proceedInstruction = new CodeInstruction(OpCodes.Nop);
        PatchInstructions.AddLabel(proceedInstruction, proceed);
        PatchInstructions.InsertBefore(
            body,
            0,
            [
                new(OpCodes.Ldarg_0),
                new(OpCodes.Ldarg_1),
                new(OpCodes.Ldarg_2),
                PatchInstructions.Call(CanRunStart),
                new(OpCodes.Brtrue, proceed),
                new(OpCodes.Ldc_I4_0),
                new(OpCodes.Ret),
                proceedInstruction,
            ]
        );
        return body;
    }

    private static bool CanRunStart(TcgGame owner, string setId, string source) =>
        TcgOpening.Current is null || s_dispatch is { } call && call.Matches(owner, setId, source);

    private static void RewriteOpeningUi(List<CodeInstruction> body, int opening)
    {
        MethodInfo modal = AccessTools.DeclaredMethod(typeof(ShopGame), nameof(ShopGame.SetModal));
        MethodInfo cursor = AccessTools.PropertySetter(typeof(Cursor), nameof(Cursor.lockState));
        MethodInfo wait = AccessTools.DeclaredMethod(typeof(TcgGame), nameof(TcgGame.WaitOpening));
        MethodInfo start = AccessTools.DeclaredMethod(
            typeof(MonoBehaviour),
            nameof(MonoBehaviour.StartCoroutine),
            [typeof(IEnumerator)]
        );
        int confine = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(cursor),
            "pack cursor"
        );
        int waitAt = PatchInstructions.RequireSingle(body, code => code.Calls(wait), "pack wait");
        PatchInstructions.Require(
            confine > 2
                && confine < opening
                && body[confine - 1].LoadsConstant(2)
                && body[confine - 2].Calls(modal)
                && body[confine - 3].LoadsConstant(1)
                && waitAt > opening
                && body[waitAt + 1].Calls(start)
                && body[waitAt + 2].opcode == OpCodes.Pop,
            "pack modal, cursor and handoff"
        );
        body[confine - 2].ReplaceWithCall(SetModal);
        body[confine].ReplaceWithCall(SetCursor);
        body[opening].ReplaceWithCall(Begin);
        body[opening + 9].ReplaceWithCall(SetModal);
        body[waitAt + 1].ReplaceWithCall(StartWait);
        body[waitAt + 2].opcode = OpCodes.Nop;
    }

    private static int FindConfirmedCredit(List<CodeInstruction> body, out int opening)
    {
        MethodInfo addPulls = AccessTools.DeclaredMethod(
            typeof(TcgCollection),
            nameof(TcgCollection.AddPulls)
        );
        MethodInfo begin = AccessTools.DeclaredMethod(
            typeof(TcgPackOpening),
            nameof(TcgPackOpening.Begin)
        );
        FieldInfo collection = AccessTools.DeclaredField(
            typeof(TcgGame),
            nameof(TcgGame.collection)
        );
        int credit = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(addPulls),
            "one TCG credit"
        );
        PatchInstructions.Require(
            credit >= 3
                && body[credit - 3].opcode == OpCodes.Ldarg_0
                && body[credit - 2].LoadsField(collection)
                && body[credit - 1].opcode == OpCodes.Ldloc_3,
            "TCG credit arguments"
        );
        opening = PatchInstructions.RequireSingle(
            body,
            instruction => instruction.Calls(begin),
            "TCG Begin"
        );
        RequireSuccessBranch(body, opening, credit);
        PatchInstructions.RequireStraightLine(body, credit - 3, credit, "TCG credit arguments");
        return credit;
    }

    private static void RequireSuccessBranch(List<CodeInstruction> body, int opening, int credit)
    {
        MethodInfo equals = AccessTools.DeclaredMethod(typeof(UnityEngine.Object), "op_Equality");
        MethodInfo modal = AccessTools.DeclaredMethod(typeof(ShopGame), nameof(ShopGame.SetModal));
        FieldInfo game = AccessTools.DeclaredField(typeof(TcgGame), nameof(TcgGame.game));
        PatchInstructions.Require(
            opening + 15 == credit
                && body[opening + 1].opcode == OpCodes.Stloc_S
                && body[opening + 2].opcode == OpCodes.Ldloc_S
                && Equals(body[opening + 1].operand, body[opening + 2].operand)
                && body[opening + 3].opcode == OpCodes.Ldnull
                && body[opening + 4].Calls(equals)
                && (
                    body[opening + 5].opcode == OpCodes.Brfalse
                    || body[opening + 5].opcode == OpCodes.Brfalse_S
                )
                && PatchInstructions.BranchesTo(body[opening + 5], body[credit - 3])
                && body[opening + 6].opcode == OpCodes.Ldarg_0
                && body[opening + 7].LoadsField(game)
                && body[opening + 8].LoadsConstant(0)
                && body[opening + 9].Calls(modal)
                && body[opening + 10].LoadsConstant(0)
                && body[credit - 4].opcode == OpCodes.Ret,
            "TCG successful Begin branch"
        );
    }

    private static void SetModal(ShopGame game, bool value)
    {
        if (s_dispatch is { } call)
        {
            call.SetModal(game, value);
        }
        else
        {
            OpeningGameCalls.Current.SetModal(game, value);
        }
    }

    private static void SetCursor(CursorLockMode mode)
    {
        if (s_dispatch is { } call)
        {
            call.SetCursor(mode);
        }
        else
        {
            OpeningGameCalls.Current.CursorMode = mode;
        }
    }

    private static TcgPackOpening? Begin(
        TcgSet set,
        List<TcgPull> pulls,
        Camera camera,
        ProductData data,
        Action<List<TcgPull>> onDone
    )
    {
        TcgPackOpening? opening = OpeningGameCalls.Current.Begin(set, pulls, camera, data, onDone);
        return s_dispatch is { } call && !call.TrackOpening(opening) ? null : opening;
    }

    private static void StartWait(MonoBehaviour owner, IEnumerator wait)
    {
        if (OpeningGameCalls.Current.Wait(owner, wait))
        {
            s_dispatch?.TrackWait();
        }
    }

    internal static void AddConfirmedPulls(TcgCollection collection, IEnumerable<TcgPull> pulls)
    {
        if (s_dispatch is { } call)
        {
            call.Credit(collection, pulls);
        }
        else
        {
            collection.AddPulls(pulls);
        }
    }
}
