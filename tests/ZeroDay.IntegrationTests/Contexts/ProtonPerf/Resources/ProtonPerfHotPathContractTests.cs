using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ProtonPerfHotPathContractTests
{
    [Fact]
    public void ModuleInstallsEveryExpectedPatchOnTheShippingMethods()
    {
        var expected = new (Type Owner, string Target, Type PatchOwner, string Patch, bool Prefix)[]
        {
            (typeof(RegisterMode), "get_NextItem", typeof(RegisterHotPathPatch), "NextItem", false),
            (typeof(RegisterMode), "Signature", typeof(RegisterHotPathPatch), "Signature", false),
            (typeof(RegisterMode), "BoundsOf", typeof(RegisterHotPathPatch), "BoundsOf", false),
            (typeof(RegisterMode), "GoodAt", typeof(RegisterHotPathPatch), "GoodAt", false),
            (typeof(RegisterMode), "Pick", typeof(RegisterHotPathPatch), "Pick", false),
            (typeof(Register), "Unseen", typeof(RegisterHotPathPatch), "Unseen", true),
            (typeof(StockBatcher), "Tick", typeof(StockRebuildPatch), "Tick", false),
            (typeof(StockBatcher), "Afford", typeof(StockRebuildPatch), "Afford", true),
        };

        Patches?[] installed = ReadModulePatches(
            expected.Select(static entry => AccessTools.DeclaredMethod(entry.Owner, entry.Target))
        );

        Assert.All(
            expected.Zip(installed),
            static pair =>
            {
                Patches info = Assert.IsType<Patches>(pair.Second);
                var patches = pair.First.Prefix ? info.Prefixes : info.Transpilers;
                Patch actual = Assert.Single(
                    patches,
                    static patch =>
                        string.Equals(
                            patch.owner,
                            "test.proton-perf.hot-path",
                            StringComparison.Ordinal
                        )
                );
                Assert.Equal(
                    AccessTools.DeclaredMethod(pair.First.PatchOwner, pair.First.Patch),
                    actual.PatchMethod
                );
            }
        );
    }

    [Theory]
    [InlineData("Signature", "CountScanned")]
    [InlineData("Pick", "PickProps")]
    public void RegisterTranspilerReplacesExactlyOneShippingHotPath(string method, string helper)
    {
        MethodInfo target = AccessTools.DeclaredMethod(typeof(RegisterMode), method);
        MethodInfo replacement = AccessTools.DeclaredMethod(typeof(RegisterHotPathPatch), helper);

        List<CodeInstruction> code = Transform(typeof(RegisterHotPathPatch), method, target);

        Assert.Single(code, instruction => instruction.Calls(replacement));
        Assert.DoesNotContain(code, instruction => OriginalHotPath(method, instruction));
    }

    [Fact]
    public void SignaturePreservesEveryHashOperandOutsideTheScannedCount()
    {
        MethodInfo signature = AccessTools.DeclaredMethod(typeof(RegisterMode), "Signature");
        MethodInfo counter = AccessTools.DeclaredMethod(
            typeof(RegisterHotPathPatch),
            "CountScanned"
        );
        FieldInfo lines = AccessTools.DeclaredField(
            typeof(CheckoutSession),
            nameof(CheckoutSession.Lines)
        );
        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(signature);
        int linesIndex = original.FindIndex(instruction => instruction.LoadsField(lines));
        int countIndex = original.FindIndex(instruction =>
            OriginalHotPath("Signature", instruction)
        );

        List<CodeInstruction> code = Transform(
            typeof(RegisterHotPathPatch),
            "Signature",
            signature
        );

        Assert.True(code[linesIndex + 1].Calls(counter));
        Assert.Equal(
            LinearOpcodes(original.Take(linesIndex + 1)),
            LinearOpcodes(code.Take(linesIndex + 1))
        );
        Assert.Equal(
            LinearOpcodes(original.Skip(countIndex + 1)),
            LinearOpcodes(code.Skip(linesIndex + 2))
        );
    }

    private static IEnumerable<(OpCode Opcode, object? Operand)> LinearOpcodes(
        IEnumerable<CodeInstruction> code
    ) =>
        code.Select(static instruction =>
            (
                instruction.opcode,
                instruction.operand switch
                {
                    Label => null,
                    LocalBuilder local => local.LocalIndex,
                    _ => instruction.operand,
                }
            )
        );

    [Fact]
    public void TickChargesThePumpImmediatelyAfterRestartingTheShippingBudgetClock()
    {
        MethodInfo tick = AccessTools.DeclaredMethod(
            typeof(StockBatcher),
            nameof(StockBatcher.Tick)
        );
        MethodInfo restart = AccessTools.DeclaredMethod(
            typeof(Stopwatch),
            nameof(Stopwatch.Restart)
        );
        MethodInfo charge = AccessTools.DeclaredMethod(typeof(StockRebuildPatch), "ChargePump");

        List<CodeInstruction> code = Transform(typeof(StockRebuildPatch), "Tick", tick);

        CodeInstruction call = Assert.Single(code, instruction => instruction.Calls(charge));
        Assert.True(code[code.IndexOf(call) - 1].Calls(restart));
    }

    private static bool OriginalHotPath(string method, CodeInstruction instruction) =>
        method switch
        {
            "Signature" => instruction.operand is MethodInfo count
                && count.DeclaringType == typeof(Enumerable)
                && string.Equals(count.Name, nameof(Enumerable.Count), StringComparison.Ordinal),
            "Pick" => instruction.opcode == OpCodes.Newarr
                && Equals(instruction.operand, typeof(string)),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

    private static List<CodeInstruction> Transform(Type owner, string method, MethodBase target)
    {
        MethodInfo transpiler = AccessTools.DeclaredMethod(owner, method);
        return (
            (IEnumerable<CodeInstruction>)
                transpiler.Invoke(null, [PatchProcessor.GetOriginalInstructions(target)])!
        ).ToList();
    }

    private static Patches?[] ReadModulePatches(IEnumerable<MethodBase> targets)
    {
        using var compilation = new ManagedPatchCompilation();
        Func<int> previousMemoryReader = CardArtPatch.ReadSystemMemoryMiB;
        try
        {
            CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
            var module = new ProtonPerfModule();
            using PatchLease lease = PatchInstaller.Install(
                "test.proton-perf.hot-path",
                module.CreatePatchPlan(),
                module.Activate
            );
            return targets.Select(Harmony.GetPatchInfo).ToArray();
        }
        finally
        {
            CardArtPatch.ReadSystemMemoryMiB = previousMemoryReader;
        }
    }
}
