using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using HarmonyLib;
using Hshop.UI.Depth;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class FurnitureSignaturePatch
{
    private const int MaxRetainedCapacity = 64 * 1024;

    private static readonly ConditionalWeakTable<DepthPcScreen, StringBuilder> Signatures = new();

    internal static IEnumerable<CodeInstruction> Refresh(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(FurnitureSignaturePatch) + "." + nameof(Refresh),
            RewriteRefresh
        );

    private static List<CodeInstruction> RewriteRefresh(List<CodeInstruction> code)
    {
        ConstructorInfo constructor = AccessTools.DeclaredConstructor(typeof(StringBuilder), []);
        MethodInfo sigChildren = AccessTools.DeclaredMethod(
            typeof(DepthPcScreen),
            nameof(DepthPcScreen.SigChildren)
        );
        MethodInfo toString = AccessTools.DeclaredMethod(typeof(object), nameof(ToString));
        int start = PatchInstructions.RequireSingle(
            code,
            instruction =>
                instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor),
            "DepthPcScreen.Refresh signature buffer"
        );
        int signature = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(sigChildren),
            "DepthPcScreen.Refresh SigChildren"
        );
        int finish = signature + 2;
        PatchInstructions.Require(
            start < signature && code[finish].IsCall(toString),
            "DepthPcScreen.Refresh signature conversion"
        );

        code[finish].ReplaceWithCall(FinishSignature);
        PatchInstructions.InsertBefore(code, finish, new CodeInstruction(OpCodes.Ldarg_0));
        code[start].ReplaceWithCall(StartSignature);
        PatchInstructions.InsertBefore(code, start, new CodeInstruction(OpCodes.Ldarg_0));
        return code;
    }

    private static StringBuilder StartSignature(DepthPcScreen screen)
    {
        StringBuilder builder = Signatures.GetValue(screen, static _ => new StringBuilder(1024));
        return builder.Clear();
    }

    private static string FinishSignature(StringBuilder builder, DepthPcScreen screen)
    {
        if (builder.Capacity > MaxRetainedCapacity)
        {
            Signatures.Remove(screen);
        }

        string? previous = screen.lastKey;
        return previous is not null && PageSignature.ContentEquals(builder, previous)
            ? previous
            : builder.ToString();
    }
}
