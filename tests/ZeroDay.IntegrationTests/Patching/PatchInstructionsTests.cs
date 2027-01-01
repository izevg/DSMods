using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using HarmonyLib;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class PatchInstructionsTests
{
    private static PatchAdmission? s_admission;

    [Fact]
    public void ForeignRebuildWithAMissingAnchorUsesIncomingIlUntilTheAnchorReturns()
    {
        const string own = "test.rewrite.local";
        const string other = "test.rewrite.foreign";
        MethodInfo original = AccessTools.DeclaredMethod(
            typeof(PatchInstructionsTests),
            nameof(Body)
        );
        var plan = new PatchPlan(admission => s_admission = admission);
        plan.Transpile(original, RewriteAnchor);
        using PatchLease lease = PatchInstaller.Install(own, plan, static _ => { });
        using var foreign = new ExactPatchScope(other);

        int initial = Body(1);
        foreign.Patch(
            original,
            transpiler: new HarmonyMethod(typeof(PatchInstructionsTests), nameof(ChangeAnchor))
            {
                priority = Priority.First,
            }
        );
        int blocked = Body(1);
        bool disabled = !lease.IsActive;
        foreign.Dispose();
        int recovered = Body(1);

        Assert.Equal(11, initial);
        Assert.Equal(5, blocked);
        Assert.True(disabled);
        Assert.Equal(11, recovered);
        Assert.True(lease.IsActive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Body(int input) => input + 2;

    private static List<CodeInstruction> RewriteAnchor(IEnumerable<CodeInstruction> source) =>
        PatchInstructions.Rewrite(
            source,
            s_admission,
            nameof(Body),
            static code => ReplaceConstant(code, 10)
        );

    private static List<CodeInstruction> ChangeAnchor(IEnumerable<CodeInstruction> source) =>
        ReplaceConstant(PatchInstructions.Copy(source), 4);

    private static List<CodeInstruction> ReplaceConstant(List<CodeInstruction> code, int value)
    {
        int index = PatchInstructions.RequireSingle(
            code,
            static instruction => instruction.LoadsConstant(2),
            nameof(Body)
        );
        code[index].opcode = OpCodes.Ldc_I4;
        code[index].operand = value;
        return code;
    }

    [Fact]
    public void CopyPreservesBranchLabelsAndExceptionBlocksWithoutSharingMutableOperands()
    {
        ILGenerator il = new DynamicMethod("CopyFixture", typeof(void), []).GetILGenerator();
        Label label = il.DefineLabel();
        Label replacement = il.DefineLabel();
        var targets = new[] { label };
        var old = new CodeInstruction(OpCodes.Switch, targets);
        old.labels.Add(label);
        old.blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));

        CodeInstruction copy = Assert.Single(PatchInstructions.Copy([old]));
        var copiedTargets = Assert.IsType<Label[]>(copy.operand);
        copiedTargets[0] = replacement;
        copy.blocks[0].blockType = ExceptionBlockType.EndExceptionBlock;

        Assert.Equal([label], copy.labels);
        Assert.Equal(label, targets[0]);
        Assert.Equal(ExceptionBlockType.BeginExceptionBlock, old.blocks[0].blockType);
        Assert.Equal(ExceptionBlockType.EndExceptionBlock, copy.blocks[0].blockType);
    }

    [Fact]
    public void AnAmbiguousPatternCannotSelectAFirstMatch()
    {
        var body = new System.Collections.Generic.List<CodeInstruction>
        {
            new(OpCodes.Call),
            new(OpCodes.Call),
        };

        var failure = Assert.Throws<PatchAnchorException>(() =>
            PatchInstructions.RequireSingle(
                body,
                instruction => instruction.opcode == OpCodes.Call,
                "ambiguous-call"
            )
        );

        Assert.Contains("ambiguous-call", failure.Message, StringComparison.Ordinal);
    }
}
