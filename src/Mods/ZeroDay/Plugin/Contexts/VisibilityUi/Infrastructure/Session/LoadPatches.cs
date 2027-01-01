using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Game.Gacha;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class LoadPatches
{
    private static readonly LoadedSessions<ShopGame> Sessions = new();

    [HarmonyPatch(
        typeof(ShopGame),
        nameof(ShopGame.InitSteps),
        [typeof(GameConfig), typeof(GameState), typeof(SaveData)]
    )]
    internal static class Init
    {
        [HarmonyPrefix]
        internal static void Before(ShopGame __instance, SaveData? load)
        {
            Sessions.Record(__instance, load != null, load?.savedAt);
        }
    }

    [HarmonyPatch(typeof(ShopGame), nameof(ShopGame.OnDestroy))]
    internal static class Destroy
    {
        [HarmonyPostfix]
        internal static void After(ShopGame __instance)
        {
            Sessions.Remove(__instance);
        }
    }

    [HarmonyPatch]
    internal static class Detect
    {
        [HarmonyTargetMethods]
        internal static MethodBase[] Targets()
        {
            return
            [
                AccessTools.Method(typeof(CleanSystem), nameof(CleanSystem.Attach)),
                AccessTools.Method(typeof(GachaSystem), nameof(GachaSystem.Attach)),
                AccessTools.Method(typeof(DepthRunner), nameof(DepthRunner.Update)),
            ];
        }

        [HarmonyTranspiler]
        internal static List<CodeInstruction> ReplaceLogCheck(
            IEnumerable<CodeInstruction> instructions,
            MethodBase original
        ) =>
            PatchInstructions.Rewrite(
                instructions,
                VisibilityUiModule.Admission,
                original,
                body => RewriteLogCheck(body, original)
            );

        private static List<CodeInstruction> RewriteLogCheck(
            List<CodeInstruction> body,
            MethodBase original
        )
        {
            string predicateName =
                original.DeclaringType == typeof(CleanSystem) ? "<Attach>b__25_0"
                : original.DeclaringType == typeof(GachaSystem) ? "<Attach>b__30_0"
                : "<Update>b__7_0";
            Type closure = AccessTools.Inner(original.DeclaringType, "<>c");
            MethodInfo predicate = AccessTools.DeclaredMethod(closure, predicateName);
            FieldInfo log = AccessTools.Field(typeof(ShopGame), nameof(ShopGame.log));
            Func<IEnumerable<(float, string)>, Func<(float, string), bool>, bool> logAny =
                Enumerable.Any;
            int start = PatchInstructions.RequireSingle(
                body,
                (index, _) => Matches(body, index, log, logAny.Method, predicate),
                "load marker predicate cache"
            );
            PatchInstructions.RemoveRange(body, start + 1, 10);
            body[start].ReplaceWithCall(WasLoaded);
            return body;
        }

        private static bool Matches(
            List<CodeInstruction> body,
            int start,
            FieldInfo log,
            MethodInfo any,
            MethodInfo predicate
        )
        {
            const int count = 11;
            if (start + count > body.Count || !body[start].LoadsField(log))
            {
                return false;
            }

            CodeInstruction branch = body[start + 3];
            CodeInstruction call = body[start + 10];
            return body[start + 1].opcode == OpCodes.Ldsfld
                && body[start + 2].opcode == OpCodes.Dup
                && (branch.opcode == OpCodes.Brtrue || branch.opcode == OpCodes.Brtrue_S)
                && body[start + 4].opcode == OpCodes.Pop
                && body[start + 5].opcode == OpCodes.Ldsfld
                && body[start + 5].operand is FieldInfo { Name: "<>9" } closure
                && closure.FieldType == predicate.DeclaringType
                && body[start + 6].opcode == OpCodes.Ldftn
                && Equals(body[start + 6].operand, predicate)
                && body[start + 7].opcode == OpCodes.Newobj
                && body[start + 7].operand is ConstructorInfo constructor
                && constructor.DeclaringType == typeof(Func<(float, string), bool>)
                && body[start + 8].opcode == OpCodes.Dup
                && body[start + 9].opcode == OpCodes.Stsfld
                && Equals(body[start + 1].operand, body[start + 9].operand)
                && call.Calls(any)
                && PatchInstructions.BranchesTo(branch, call);
        }

        internal static bool WasLoaded(ShopGame game)
        {
            if (VisibilityUiModule.CanPatch && Sessions.Find(game) is { } session)
            {
                return session.Loaded;
            }

            // Compatibility for a game initialized before the plugin was applied.
            foreach ((float _, string text) in game.log)
            {
                if (text.StartsWith("Loaded day", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
