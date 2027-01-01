using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Patching;

public static class PatchInstructions
{
    // HarmonyX exposes the Mono mscorlib Label in this field. Keep that type out of the
    // netstandard plugin signature and inspect it only while the transpilers are applied.
    private static readonly FieldInfo Labels = AccessTools.DeclaredField(
        typeof(CodeInstruction),
        "labels"
    );

    internal static List<CodeInstruction> Copy(IEnumerable<CodeInstruction> instructions)
    {
        var result = new List<CodeInstruction>();
        foreach (CodeInstruction old in instructions)
        {
            var copy = new CodeInstruction(old);
            if (copy.operand is Array targets)
            {
                copy.operand = targets.Clone();
            }

            for (int index = 0; index < copy.blocks.Count; index++)
            {
                ExceptionBlock block = copy.blocks[index];
                copy.blocks[index] = new ExceptionBlock(block.blockType, block.catchType);
            }

            result.Add(copy);
        }

        return result;
    }

    internal static List<CodeInstruction> Rewrite(
        IEnumerable<CodeInstruction> incoming,
        PatchAdmission? admission,
        object site,
        Func<List<CodeInstruction>, List<CodeInstruction>> transform
    )
    {
        List<CodeInstruction> original =
            incoming as List<CodeInstruction> ?? new List<CodeInstruction>(incoming);
        try
        {
            List<CodeInstruction> rewritten = transform(Copy(original));
            admission?.ReportMatch(site);
            return rewritten;
        }
        catch (PatchAnchorException error) when (admission?.WasPublished == true)
        {
            admission.ReportMismatch(site, error.Message);
            return original;
        }
    }

    internal static bool MatchesOriginal(
        IReadOnlyList<CodeInstruction> incoming,
        MethodBase original
    )
    {
        IReadOnlyList<CodeInstruction> native = OriginalInstructions(original);
        return native.Count == incoming.Count
            && MatchesRegion(incoming, 0, native, 0, native.Count);
    }

    internal static IReadOnlyList<CodeInstruction> OriginalInstructions(MethodBase original)
    {
        MethodInfo read = typeof(PatchProcessor)
            .GetMethods()
            .Single(method =>
                string.Equals(
                    method.Name,
                    nameof(PatchProcessor.GetOriginalInstructions),
                    StringComparison.Ordinal
                ) && !method.GetParameters()[1].ParameterType.IsByRef
            );
        return (IReadOnlyList<CodeInstruction>)read.Invoke(null, [original, null])!;
    }

    internal static bool MatchesRegion(
        IReadOnlyList<CodeInstruction> incoming,
        int from,
        IReadOnlyList<CodeInstruction> native,
        int start,
        int length
    )
    {
        if (
            from < 0
            || start < 0
            || from + length > incoming.Count
            || start + length > native.Count
        )
        {
            return false;
        }

        for (int index = 0; index < length; index++)
        {
            CodeInstruction a = incoming[from + index];
            CodeInstruction b = native[start + index];
            if (
                a.opcode != b.opcode
                || a.blocks.Count != b.blocks.Count
                || !SameOperand(a, b, incoming, native, from - start)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameOperand(
        CodeInstruction a,
        CodeInstruction b,
        IReadOnlyList<CodeInstruction> incoming,
        IReadOnlyList<CodeInstruction> native,
        int offset
    )
    {
        if (a.operand is LocalBuilder local && b.operand is LocalBuilder expected)
        {
            return local.LocalIndex == expected.LocalIndex && local.LocalType == expected.LocalType;
        }

        if (a.opcode.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget)
        {
            return Destination(incoming, a) == Destination(native, b) + offset;
        }

        return a.opcode.OperandType != OperandType.InlineSwitch && Equals(a.operand, b.operand);
    }

    private static int Destination(IReadOnlyList<CodeInstruction> body, CodeInstruction branch)
    {
        for (int index = 0; index < body.Count; index++)
        {
            if (BranchesTo(branch, body[index]))
            {
                return index;
            }
        }

        return -1;
    }

    internal static void AddLabel(CodeInstruction instruction, object label) =>
        ((IList)Labels.GetValue(instruction)!).Add(label);

    internal static bool BranchesTo(CodeInstruction branch, CodeInstruction target)
    {
        return branch.opcode.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch
            && branch.operand is not null
            && Labels.GetValue(target) is IList labels
            && labels.Contains(branch.operand);
    }

    internal static bool LoadsLocal(this CodeInstruction instruction)
    {
        OpCode opcode = instruction.opcode;
        return opcode == OpCodes.Ldloc
            || opcode == OpCodes.Ldloc_S
            || opcode == OpCodes.Ldloc_0
            || opcode == OpCodes.Ldloc_1
            || opcode == OpCodes.Ldloc_2
            || opcode == OpCodes.Ldloc_3;
    }

    internal static int RequireSingle(
        List<CodeInstruction> code,
        Predicate<CodeInstruction> match,
        string site
    )
    {
        int index = code.FindIndex(match);
        Require(index >= 0 && code.FindIndex(index + 1, match) < 0, site);
        return index;
    }

    internal static int RequireSingle(
        IReadOnlyList<CodeInstruction> code,
        Func<int, CodeInstruction, bool> match,
        string site
    )
    {
        int found = -1;
        for (int index = 0; index < code.Count; index++)
        {
            if (match(index, code[index]))
            {
                Require(found < 0, site);
                found = index;
            }
        }

        Require(found >= 0, site);
        return found;
    }

    internal static void Require(bool expected, string site)
    {
        if (!expected)
        {
            throw new PatchAnchorException(site);
        }
    }

    internal static bool IsCall(this CodeInstruction instruction, MethodInfo method)
    {
        return (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
            && Equals(instruction.operand, method);
    }

    internal static void ReplaceWithCall(this CodeInstruction instruction, Delegate replacement)
    {
        instruction.opcode = OpCodes.Call;
        instruction.operand = replacement.Method;
    }

    internal static CodeInstruction Call(Delegate replacement)
    {
        return new CodeInstruction(OpCodes.Call, replacement.Method);
    }

    internal static void InsertBefore(
        List<CodeInstruction> code,
        int index,
        params CodeInstruction[] inserted
    )
    {
        CodeInstruction original = code[index];
        Require(original.blocks.Count == 0, "insertion at an exception boundary");
        var next = new CodeInstruction(original.opcode, original.operand);
        original.opcode = inserted[0].opcode;
        original.operand = inserted[0].operand;
        inserted[0] = original;
        code[index] = next;
        code.InsertRange(index, inserted);
    }

    internal static void RequireStraightLine(
        IReadOnlyList<CodeInstruction> code,
        int first,
        int last,
        string site
    )
    {
        for (int index = first + 1; index <= last; index++)
        {
            Require(
                code[index].blocks.Count == 0 && Labels.GetValue(code[index]) is IList { Count: 0 },
                site
            );
        }
    }

    internal static void RemoveRange(List<CodeInstruction> code, int start, int count)
    {
        // These known ranges only contain branches within the range. Reject external entries.
        int end = start + count;
        var internalLabels = new HashSet<object>();
        for (int index = start; index < end; index++)
        {
            Require(code[index].blocks.Count == 0, "removal at an exception boundary");
            if (Labels.GetValue(code[index]) is IEnumerable labels)
            {
                foreach (object label in labels)
                {
                    internalLabels.Add(label);
                }
            }
        }

        for (int index = 0; index < code.Count; index++)
        {
            if (index < start || index >= end)
            {
                Require(!BranchesInto(code[index], internalLabels), "branch into removed IL");
            }
        }

        code.RemoveRange(start, count);
    }

    private static bool BranchesInto(CodeInstruction instruction, HashSet<object> labels)
    {
        if (instruction.opcode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch))
        {
            return false;
        }

        if (instruction.operand is Array targets)
        {
            foreach (object target in targets)
            {
                if (labels.Contains(target))
                {
                    return true;
                }
            }

            return false;
        }

        return instruction.operand is { } targetLabel && labels.Contains(targetLabel);
    }
}

[SuppressMessage(
    "Design",
    "CA1032",
    Justification = "A failed IL anchor always carries its site name."
)]
internal sealed class PatchAnchorException(string site)
    : InvalidOperationException($"Unexpected game IL at {site}.");
