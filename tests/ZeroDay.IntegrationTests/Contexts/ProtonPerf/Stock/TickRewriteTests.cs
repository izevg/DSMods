using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TickRewriteTests
{
    private static readonly MethodInfo Tick = AccessTools.DeclaredMethod(
        typeof(StockBatcher),
        nameof(StockBatcher.Tick)
    );
    private static readonly FieldInfo Phase = AccessTools.DeclaredField(
        typeof(StockBatcher),
        nameof(StockBatcher.phasePump)
    );
    private static readonly FieldInfo List = AccessTools.DeclaredField(
        typeof(StockBatcher),
        nameof(StockBatcher.list)
    );
    private static readonly MethodInfo Remove = AccessTools.DeclaredMethod(
        typeof(List<StockBatcher.Batch>),
        nameof(List<StockBatcher.Batch>.RemoveAt)
    );
    private static List<StockBatcher.Batch> s_other = [];

    [Theory]
    [InlineData(nameof(CombinedMeasurement))]
    [InlineData(nameof(ExtraPump))]
    public void ForeignPumpChangesLeaveTheIncomingClockLogicAndKeepCursorRepair(string edit)
    {
        using var compiled = new ManagedPatchCompilation(Tick);
        using var foreign = Install(edit);
        using PatchLease? local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), Tick);

        Assert.NotNull(local);
        StockRebuildPatch.TickRewrites? effective = StockRebuildPatch.EffectiveTick;
        Assert.NotNull(effective);
        Assert.False(effective.Pump);
        Assert.True(effective.Cursor);
    }

    [Fact]
    public void ForeignRemovalReceiverDisablesOnlyTheNativeCursorRewrite()
    {
        using var compiled = new ManagedPatchCompilation(Tick);
        using var foreign = Install(nameof(ForeignRemoval));
        using PatchLease? local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), Tick);

        Assert.NotNull(local);
        StockRebuildPatch.TickRewrites? effective = StockRebuildPatch.EffectiveTick;
        Assert.NotNull(effective);
        Assert.True(effective.Pump);
        Assert.False(effective.Cursor);
    }

    [Fact]
    public void RemovingAnIncompatibleProviderRebuildsTheBudgetWrapper()
    {
        using var compiled = new ManagedPatchCompilation(Tick);
        using PatchLease? local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), Tick);
        using var foreign = Install(nameof(CombinedMeasurement));
        Assert.False(StockRebuildPatch.EffectiveTick!.Pump);

        foreign.Dispose();

        Assert.True(StockRebuildPatch.EffectiveTick!.Pump);
    }

    [Fact]
    public void WaitDecisionIsInsertedImmediatelyAfterNativeVisibility()
    {
        List<CodeInstruction> body = StockRebuildPatch
            .Tick(PatchInstructions.OriginalInstructions(Tick))
            .ToList();
        MethodInfo show = AccessTools.DeclaredMethod(
            typeof(StockBatcher.Batch),
            nameof(StockBatcher.Batch.Show)
        );
        MethodInfo wait = AccessTools.DeclaredMethod(
            typeof(StockRebuildPatch),
            "ShouldWaitWithOriginals"
        );

        int showIndex = body.FindIndex(code => code.Calls(show));

        Assert.True(showIndex >= 0);
        Assert.Equal(showIndex + 2, body.FindIndex(code => code.Calls(wait)));
    }

    private static ExactPatchScope Install(string name)
    {
        var scope = new ExactPatchScope("tests.stock.foreign");
        try
        {
            scope.Patch(Tick, transpiler: new HarmonyMethod(typeof(TickRewriteTests), name));
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private static List<CodeInstruction> CombinedMeasurement(IEnumerable<CodeInstruction> incoming)
    {
        var body = incoming.ToList();
        int store = body.FindLastIndex(instruction => instruction.StoresField(Phase));
        PatchInstructions.InsertBefore(
            body,
            store,
            new CodeInstruction(OpCodes.Ldc_R8, 3d),
            new CodeInstruction(OpCodes.Add)
        );
        return body;
    }

    private static IEnumerable<CodeInstruction> ExtraPump(IEnumerable<CodeInstruction> incoming) =>
        incoming
            .Prepend(new CodeInstruction(OpCodes.Pop))
            .Prepend(
                new CodeInstruction(
                    OpCodes.Call,
                    AccessTools.DeclaredMethod(typeof(StockCovers), nameof(StockCovers.Pump))
                )
            );

    private static List<CodeInstruction> ForeignRemoval(IEnumerable<CodeInstruction> incoming)
    {
        var body = incoming.ToList();
        int index = body.FindIndex(instruction => instruction.Calls(Remove));
        Assert.True(body[index - 2].LoadsField(List));
        body[index - 2].operand = AccessTools.DeclaredField(
            typeof(TickRewriteTests),
            nameof(s_other)
        );
        return body;
    }
}
