using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using HarmonyLib;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class CardArtPatch
{
    private static int s_systemMemoryMiB;

    [ThreadStatic]
    private static Init? s_initializing;

    internal sealed class Init(Init? previous, TcgGame? prior)
    {
        internal Init? Previous { get; } = previous;
        internal TcgGame? Prior { get; } = prior;
        internal TcgGame? Created { get; set; }
    }

    internal static Func<int> ReadSystemMemoryMiB { get; set; } =
        static () => SystemInfo.systemMemorySize;

    internal static ConfigEntry<float>? ConfiguredIdleSeconds { get; set; }

    internal static void DeclareInit(PatchPlan plan)
    {
        plan.Patch(
            AccessTools.DeclaredMethod(typeof(TcgGame), nameof(TcgGame.OnGameInit)),
            prefix: new HarmonyMethod(typeof(CardArtPatch), nameof(BeforeTcgGameInit)),
            postfix: new HarmonyMethod(typeof(CardArtPatch), nameof(AfterTcgGameInit))
            {
                priority = Priority.Last,
            },
            transpiler: new HarmonyMethod(typeof(CardArtPatch), nameof(TrackTcgGameInit)),
            finalizer: new HarmonyMethod(typeof(CardArtPatch), nameof(EndTcgGameInit))
        );
    }

    internal static void BeforeTcgGameInit(out Init __state)
    {
        __state = new Init(s_initializing, TcgGame.Instance);
        s_initializing = __state;
    }

    internal static void AfterTcgGameInit(ShopGame? g, Init? __state, bool __runOriginal)
    {
        if (
            !__runOriginal
            || !ProtonPerfModule.CanPatch
            || __state?.Created is not { } created
            || ReferenceEquals(created, __state.Prior)
            || created == null
            || g == null
            || !ReferenceEquals(created, TcgGame.Instance)
            || !ReferenceEquals(created.game, g)
            || created.collection is null
        )
        {
            return;
        }

        ParentToShop(created, g);
    }

    internal static void EndTcgGameInit(Init? __state)
    {
        if (__state is not null && ReferenceEquals(s_initializing, __state))
        {
            s_initializing = __state.Previous;
        }
    }

    internal static List<CodeInstruction> TrackTcgGameInit(IEnumerable<CodeInstruction> incoming) =>
        PatchInstructions.Rewrite(
            incoming,
            ProtonPerfModule.Admission,
            nameof(TrackTcgGameInit),
            RewriteInit
        );

    private static List<CodeInstruction> RewriteInit(List<CodeInstruction> body)
    {
        int add = PatchInstructions.RequireSingle(
            body,
            static instruction =>
                instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(GameObject)
                && method.IsGenericMethod
                && method.GetGenericArguments()[0] == typeof(TcgGame)
                && string.Equals(
                    method.Name,
                    nameof(GameObject.AddComponent),
                    StringComparison.Ordinal
                ),
            "TCG initialization component"
        );
        PatchInstructions.RequireStraightLine(body, add, add + 1, "TCG initialization component");
        body.InsertRange(
            add + 1,
            [new CodeInstruction(OpCodes.Dup), PatchInstructions.Call(TrackCreated)]
        );
        return body;
    }

    private static void TrackCreated(TcgGame created)
    {
        if (s_initializing is { } init)
        {
            init.Created = created;
        }
    }

    internal static void ParentToShop(TcgGame tcg, ShopGame g)
    {
        if (tcg.transform.parent != g.transform)
        {
            tcg.transform.SetParent(g.transform, worldPositionStays: true);
        }
    }

    internal static void BeforeTcgGameDestroy(TcgGame __instance)
    {
        TcgBinder binder = TcgBinder.inst;
        if (binder == null || binder.game != __instance)
        {
            return;
        }

        if (binder.visible)
        {
            TcgBinder.Hide();
        }
        else
        {
            __instance.Changed -= binder.Rebuild;
        }

        binder.game = null;
    }

    internal static void AfterBinderHide()
    {
        TcgBinder binder = TcgBinder.inst;
        if (binder != null && !binder.visible)
        {
            binder.game = null;
        }
    }

    internal static bool BeforeFreeCardArt(TcgGame __instance)
    {
        return __instance != null
            && __instance == TcgGame.Instance
            && __instance.game != null
            && __instance.game == ShopGame.Instance;
    }

    internal static IEnumerable<CodeInstruction> FreeCardArt(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(CardArtPatch) + "." + nameof(FreeCardArt),
            RewriteFreeCardArt
        );

    private static List<CodeInstruction> RewriteFreeCardArt(List<CodeInstruction> code)
    {
        s_systemMemoryMiB = ReadSystemMemoryMiB();

        MethodInfo trim = AccessTools.DeclaredMethod(typeof(TcgLibrary), nameof(TcgLibrary.Trim));
        int call = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(trim),
            "TcgGame.FreeCardArt Trim"
        );
        int delay = PatchInstructions.RequireSingle(
            code,
            static instruction =>
                instruction.opcode == OpCodes.Ldc_R4
                && Equals(instruction.operand, CardArtTrimBudget.OriginalIdleSeconds),
            "TcgGame.FreeCardArt idle delay"
        );
        PatchInstructions.Require(code[call - 1].LoadsConstant(3), "TcgGame.FreeCardArt step size");
        code[delay].ReplaceWithCall(IdleSeconds);
        code[call - 1].opcode = OpCodes.Ldc_I4_1;
        code[call - 1].operand = null;
        return code;
    }

    internal static IEnumerable<CodeInstruction> Trim(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(CardArtPatch) + "." + nameof(Trim),
            RewriteTrim
        );

    private static List<CodeInstruction> RewriteTrim(List<CodeInstruction> code)
    {
        int array = PatchInstructions.RequireSingle(
            code,
            static instruction =>
                instruction.opcode == OpCodes.Newarr
                && Equals(instruction.operand, typeof(Texture2D)),
            "TcgLibrary.Trim texture array"
        );
        int start = array - 1;
        int length = code.FindIndex(
            array + 1,
            static instruction => instruction.opcode == OpCodes.Ldlen
        );
        FieldInfo front = AccessTools.DeclaredField(
            typeof(TcgLibrary.Entry),
            nameof(TcgLibrary.Entry.front)
        );
        int firstTexture = array + 4;
        PatchInstructions.Require(
            code[start].LoadsConstant(3)
                && code[firstTexture].LoadsField(front)
                && code[firstTexture - 1].LoadsLocal()
                && length > firstTexture
                && code[length + 1].opcode == OpCodes.Conv_I4
                && (
                    code[length + 2].opcode == OpCodes.Blt
                    || code[length + 2].opcode == OpCodes.Blt_S
                ),
            "TcgLibrary.Trim texture loop"
        );
        CodeInstruction entry = code[firstTexture - 1];
        PatchInstructions.RemoveRange(code, start, length + 3 - start);
        code.InsertRange(
            start,
            [
                new CodeInstruction(entry.opcode, entry.operand),
                new CodeInstruction(OpCodes.Ldarg_0),
                PatchInstructions.Call(ReleaseTextures),
            ]
        );
        return code;
    }

    internal static float IdleSeconds()
    {
        float configured =
            ConfiguredIdleSeconds != null
                ? ConfiguredIdleSeconds.Value
                : CardArtTrimBudget.DefaultIdleSeconds;
        return CardArtTrimBudget.IdleSeconds(s_systemMemoryMiB, configured);
    }

    private static void ReleaseTextures(TcgLibrary.Entry entry, int max)
    {
        if (max == CardArtTrimBudget.CardsPerStep)
        {
            // Entries scheduled for later frames can become visible again before their turn.
            foreach (TcgLibrary.Entry remaining in TcgLibrary.shown.Values)
            {
                TcgLibrary.kept.Add(remaining.front);
                TcgLibrary.kept.Add(remaining.fx);
                TcgLibrary.kept.Add(remaining.normal);
            }
        }

        ReleaseUnusedTexture(entry.front);
        ReleaseUnusedTexture(entry.fx);
        ReleaseUnusedTexture(entry.normal);
    }

    private static void ReleaseUnusedTexture(Texture2D texture)
    {
        if (texture != null && !TcgLibrary.kept.Contains(texture))
        {
            Resources.UnloadAsset(texture);
        }
    }
}
