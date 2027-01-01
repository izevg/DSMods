using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using HarmonyLib;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class MopOrderPatches
{
    internal static class Refuse
    {
        internal static void After(
            CleanSystem __instance,
            FurnitureDef def,
            ref (string en, string ja)? __result
        )
        {
            if (__result.HasValue || !CleanSystem.IsMop(def) || __instance.d?.data is not { } data)
            {
                return;
            }

            if (
                MopOrders.HasPendingMop(
                    data.fixtures.Where(static fixture => fixture?.status == FixtureStatus.Boxed)
                        .Select(static fixture => fixture.defId),
                    data.orders.Select(static order => order?.defId)
                )
            )
            {
                __result = ("A mop is already ordered", "モップはもう注文済み");
            }
        }
    }

    internal static class DeliverMops
    {
        internal static bool Before(CleanSystem __instance)
        {
            return !VisibilityUiModule.CanPatch || __instance.mop == null;
        }

        internal static List<CodeInstruction> KeepExtraOrders(
            IEnumerable<CodeInstruction> instructions
        ) =>
            PatchInstructions.Rewrite(
                instructions,
                VisibilityUiModule.Admission,
                nameof(KeepExtraOrders),
                RewriteRemoval
            );

        private static List<CodeInstruction> RewriteRemoval(List<CodeInstruction> body)
        {
            int removal = FindBoxedRemoval(body);
            CodeInstruction boxedCheck = body[removal - 3];
            int skip = PatchInstructions.RequireSingle(
                body,
                instruction => PatchInstructions.BranchesTo(boxedCheck, instruction),
                "CleanSystem.DeliverMops next order"
            );
            PatchInstructions.Require(
                skip > removal
                    && body[skip].opcode == OpCodes.Ldloc_1
                    && PatchInstructions.BranchesTo(body[removal - 7], body[skip]),
                "CleanSystem.DeliverMops loop continuation"
            );
            PatchInstructions.RequireStraightLine(
                body,
                removal - 2,
                removal,
                "CleanSystem.DeliverMops RemoveAt arguments"
            );

            body[removal].ReplaceWithCall(TryRemoveOrder);
            PatchInstructions.InsertBefore(body, removal, new CodeInstruction(OpCodes.Ldarg_0));
            body.Insert(removal + 2, new CodeInstruction(OpCodes.Brfalse, boxedCheck.operand));
            return body;
        }

        private static int FindBoxedRemoval(List<CodeInstruction> body)
        {
            MethodInfo removeAt = AccessTools.Method(
                typeof(List<FixtureRecord>),
                nameof(List<FixtureRecord>.RemoveAt)
            );
            FieldInfo status = AccessTools.DeclaredField(
                typeof(FixtureRecord),
                nameof(FixtureRecord.status)
            );
            FieldInfo defId = AccessTools.DeclaredField(
                typeof(FixtureRecord),
                nameof(FixtureRecord.defId)
            );
            MethodInfo notEqual = AccessTools.DeclaredMethod(typeof(string), "op_Inequality");
            return PatchInstructions.RequireSingle(
                body,
                (index, code) =>
                    index >= 11
                    && code.Calls(removeAt)
                    && body[index - 11].opcode == OpCodes.Ldloc_2
                    && body[index - 10].LoadsField(defId)
                    && body[index - 9].opcode == OpCodes.Ldstr
                    && Equals(body[index - 9].operand, "mop")
                    && body[index - 8].Calls(notEqual)
                    && (
                        body[index - 7].opcode == OpCodes.Brtrue
                        || body[index - 7].opcode == OpCodes.Brtrue_S
                    )
                    && body[index - 6].opcode == OpCodes.Ldloc_2
                    && body[index - 5].LoadsField(status)
                    && body[index - 4].LoadsConstant((long)FixtureStatus.Boxed)
                    && (
                        body[index - 3].opcode == OpCodes.Bne_Un
                        || body[index - 3].opcode == OpCodes.Bne_Un_S
                    )
                    && body[index - 2].opcode == OpCodes.Ldloc_0
                    && body[index - 1].opcode == OpCodes.Ldloc_1
                    && code.blocks.Count == 0,
                "CleanSystem.DeliverMops boxed order removal"
            );
        }

        internal static bool TryRemoveOrder(
            List<FixtureRecord> fixtures,
            int index,
            CleanSystem system
        )
        {
            if (VisibilityUiModule.CanPatch && system.mop != null)
            {
                return false;
            }

            fixtures.RemoveAt(index);
            return true;
        }
    }
}
