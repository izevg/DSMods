using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using DojinshiShop.ZeroDay.Domain.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Game.Gacha;
using Hshop.Tcg;
using Hshop.UI;
using Hshop.UI.Depth;
using Hshop.UI.ViewModels;
using MonoMod.Utils;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TranspilerContractTests
{
    private static float s_toggleFloorDirt;
    private static float s_observedToggleThreshold;
    private static bool s_toggleLeaveCalled;

    private static List<CodeInstruction> OriginalInstructions(MethodBase target)
    {
        Assert.NotNull(target);
        return PatchProcessor.GetOriginalInstructions(target);
    }

    private static List<CodeInstruction> InvokeTranspiler(
        Type patchType,
        string methodName,
        MethodBase target
    )
    {
        MethodInfo transpiler =
            patchType.GetMethod(
                methodName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            ) ?? throw new MissingMethodException(patchType.FullName, methodName);
        List<CodeInstruction> instructions = OriginalInstructions(target);
        object[] arguments =
            transpiler.GetParameters().Length == 2 ? [instructions, target] : [instructions];
        object? result = transpiler.Invoke(null, arguments);
        return Assert.IsAssignableFrom<IEnumerable<CodeInstruction>>(result).ToList();
    }

    [Fact]
    public void StockBatcherTickTranspilerEmitsRefreshCursorAfterRemovalAndAdjustsShiftedSlot()
    {
        MethodBase target = AccessTools.DeclaredMethod(
            typeof(StockBatcher),
            nameof(StockBatcher.Tick)
        );
        FieldInfo cursorField = AccessTools.DeclaredField(typeof(StockBatcher), "refreshCursor");
        MethodInfo removeAt = AccessTools.DeclaredMethod(
            typeof(List<StockBatcher.Batch>),
            nameof(List<StockBatcher.Batch>.RemoveAt)
        );
        MethodInfo afterRemoval = AccessTools.DeclaredMethod(
            typeof(RefreshCursor),
            nameof(RefreshCursor.AfterRemoval)
        );

        List<CodeInstruction> patched = InvokeTranspiler(
            typeof(StockRebuildPatch),
            nameof(StockRebuildPatch.Tick),
            target
        );

        int removeIndex = patched.FindIndex(i =>
            (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt)
            && Equals(i.operand, removeAt)
        );
        Assert.True(removeIndex > 0, "Expected List<Batch>.RemoveAt in StockBatcher.Tick.");
        Assert.Equal(OpCodes.Ldsfld, patched[removeIndex + 1].opcode);
        Assert.Equal(cursorField, patched[removeIndex + 1].operand);
        Assert.Equal(OpCodes.Call, patched[removeIndex + 2].opcode);
        Assert.Equal(afterRemoval, patched[removeIndex + 2].operand);
        Assert.Equal(OpCodes.Stsfld, patched[removeIndex + 3].opcode);
        Assert.Equal(cursorField, patched[removeIndex + 3].operand);
    }

    [Fact]
    public void HsScreenConstructorTranspilerTracksExactScreenChangedSubscription()
    {
        ConstructorInfo target = AccessTools.DeclaredConstructor(
            typeof(HsScreen),
            [typeof(HsUIRoot), typeof(UiScreen), typeof(string)]
        );
        MethodInfo tracker = AccessTools.DeclaredMethod(
            typeof(UiLifecyclePatches),
            nameof(UiLifecyclePatches.SubscribeScreenChanged)
        );

        List<CodeInstruction> patched = InvokeTranspiler(
            typeof(UiLifecyclePatches),
            nameof(UiLifecyclePatches.TrackScreenSubscription),
            target
        );

        int callIndex = patched.FindIndex(i =>
            i.opcode == OpCodes.Call && Equals(i.operand, tracker)
        );
        Assert.True(callIndex >= 1);
        Assert.Equal(OpCodes.Ldarg_0, patched[callIndex - 1].opcode);
    }

    [Fact]
    public void RobotVacToggleTranspilerRaisesThresholdToPointZeroEightAndExecutesBothSides()
    {
        MethodInfo toggle = AccessTools.DeclaredMethod(typeof(RobotVac), nameof(RobotVac.Toggle));
        MethodInfo pickTarget = AccessTools.DeclaredMethod(
            typeof(RobotVac),
            "PickTarget",
            [typeof(float)]
        );

        List<CodeInstruction> patched = InvokeTranspiler(
            typeof(RobotVacLifetime),
            "UseCleaningThreshold",
            toggle
        );

        int pickCall = patched.FindIndex(i => i.Calls(pickTarget));
        Assert.True(pickCall > 0, "Expected PickTarget(float) call in RobotVac.Toggle.");
        Assert.True(
            patched[pickCall - 1]
                .Calls(
                    AccessTools.DeclaredMethod(
                        typeof(RobotVacLifetime),
                        nameof(RobotVacLifetime.ManualStartThreshold)
                    )
                )
        );

        Func<RobotVac, string?> compiledToggle = CompileTransformedToggle(toggle, patched);

        RobotVac belowThresholdRobot = FakeUnityObject.CreateLive<RobotVac>();
        belowThresholdRobot.mode = RobotVac.Mode.Docked;
        s_toggleFloorDirt = 0.05f;
        s_observedToggleThreshold = -1f;
        s_toggleLeaveCalled = false;

        string? refusedMessage = compiledToggle(belowThresholdRobot);

        Assert.Equal(0.08f, s_observedToggleThreshold);
        Assert.NotNull(refusedMessage);
        Assert.False(s_toggleLeaveCalled);

        RobotVac aboveThresholdRobot = FakeUnityObject.CreateLive<RobotVac>();
        aboveThresholdRobot.mode = RobotVac.Mode.Docked;
        s_toggleFloorDirt = 0.10f;
        s_observedToggleThreshold = -1f;
        s_toggleLeaveCalled = false;

        string? startedMessage = compiledToggle(aboveThresholdRobot);

        Assert.Equal(0.08f, s_observedToggleThreshold);
        Assert.Null(startedMessage);
        Assert.True(s_toggleLeaveCalled);
        Assert.Equal(20f, aboveThresholdRobot.charge);
    }

    [Fact]
    public void CardArtFreeCardArtTranspilerReplacesIdleDelayAndStepSizeUnderControlledMemory()
    {
        MethodInfo freeCardArt = AccessTools.DeclaredMethod(
            typeof(TcgGame),
            nameof(TcgGame.FreeCardArt)
        );
        MethodInfo trim = AccessTools.DeclaredMethod(typeof(TcgLibrary), nameof(TcgLibrary.Trim));
        MethodInfo idleSeconds = AccessTools.DeclaredMethod(
            typeof(CardArtPatch),
            nameof(CardArtPatch.IdleSeconds)
        );
        Func<int> prevReader = CardArtPatch.ReadSystemMemoryMiB;
        var prevConfigured = CardArtPatch.ConfiguredIdleSeconds;
        try
        {
            CardArtPatch.ConfiguredIdleSeconds = null;
            CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
            List<CodeInstruction> patchedHighMem = InvokeTranspiler(
                typeof(CardArtPatch),
                nameof(CardArtPatch.FreeCardArt),
                freeCardArt
            );

            int idleCall = patchedHighMem.FindIndex(i => i.Calls(idleSeconds));
            int trimCall = patchedHighMem.FindIndex(i => i.Calls(trim));
            Assert.True(idleCall >= 0, "Expected CardArtPatch.IdleSeconds call in FreeCardArt.");
            Assert.True(trimCall >= 1, "Expected TcgLibrary.Trim call in FreeCardArt.");
            Assert.True(patchedHighMem[trimCall - 1].LoadsConstant(CardArtTrimBudget.CardsPerStep));
            Assert.DoesNotContain(
                patchedHighMem,
                static i =>
                    i.opcode == OpCodes.Ldc_R4
                    && Equals(i.operand, CardArtTrimBudget.OriginalIdleSeconds)
            );
            Assert.Equal(CardArtTrimBudget.DefaultIdleSeconds, CardArtPatch.IdleSeconds());

            CardArtPatch.ReadSystemMemoryMiB = static () => 16 * 1024;
            List<CodeInstruction> patchedLowMem = InvokeTranspiler(
                typeof(CardArtPatch),
                nameof(CardArtPatch.FreeCardArt),
                freeCardArt
            );
            Assert.NotEmpty(patchedLowMem);
            Assert.Equal(CardArtTrimBudget.OriginalIdleSeconds, CardArtPatch.IdleSeconds());
        }
        finally
        {
            CardArtPatch.ReadSystemMemoryMiB = prevReader;
            CardArtPatch.ConfiguredIdleSeconds = prevConfigured;
        }
    }

    [Theory]
    [InlineData(nameof(Register.Begin), 0.08f)]
    [InlineData(nameof(Register.ScanOne), 0.06f)]
    public void RegisterStackUsesCounterThicknessAsTheInputToItsOriginalClamp(
        string method,
        float limit
    )
    {
        MethodInfo target = AccessTools.DeclaredMethod(typeof(Register), method);
        MethodInfo thickness = AccessTools.DeclaredMethod(
            typeof(CounterTapestryThickness),
            string.Equals(method, nameof(Register.Begin), StringComparison.Ordinal)
                ? nameof(CounterTapestryThickness.BeginThickness)
                : nameof(CounterTapestryThickness.ScanThickness)
        );
        MethodInfo clamp = AccessTools.DeclaredMethod(
            typeof(UnityEngine.Mathf),
            nameof(UnityEngine.Mathf.Clamp),
            [typeof(float), typeof(float), typeof(float)]
        );

        List<CodeInstruction> patched = InvokeTranspiler(
            typeof(CounterTapestryThickness),
            method,
            target
        );

        CodeInstruction call = Assert.Single(patched, instruction => instruction.Calls(thickness));
        List<CodeInstruction> clampInput = patched
            .Skip(patched.IndexOf(call) + 1)
            .Where(static instruction => instruction.opcode != OpCodes.Nop)
            .Take(3)
            .ToList();
        Assert.Equal(3, clampInput.Count);
        Assert.True(clampInput[0].LoadsConstant(0.004f));
        Assert.True(clampInput[1].LoadsConstant(limit));
        Assert.True(clampInput[2].Calls(clamp));
    }

    [Fact]
    public void AllShippingTranspilersTransformTargetMethodsWithoutError()
    {
        Func<int> prevReader = CardArtPatch.ReadSystemMemoryMiB;
        try
        {
            CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
            var targets = CheckoutRobotAndUiTargets().Concat(PerformanceTargets()).ToArray();

            List<(List<CodeInstruction> Original, List<CodeInstruction> Patched)> collected = new(
                targets.Length
            );
            foreach (var entry in targets)
            {
                List<CodeInstruction> original = OriginalInstructions(entry.Target);
                List<CodeInstruction> patched = InvokeTranspiler(
                    entry.PatchType,
                    entry.MethodName,
                    entry.Target
                );
                collected.Add((original, patched));
            }

            foreach (var pair in collected)
            {
                Assert.NotEmpty(pair.Patched);
                bool changed =
                    pair.Original.Count != pair.Patched.Count
                    || Enumerable
                        .Range(0, pair.Original.Count)
                        .Any(idx =>
                            pair.Original[idx].opcode != pair.Patched[idx].opcode
                            || !Equals(pair.Original[idx].operand, pair.Patched[idx].operand)
                        );
                Assert.True(changed, "Transpiler left shipping IL completely unmodified.");
            }
        }
        finally
        {
            CardArtPatch.ReadSystemMemoryMiB = prevReader;
        }
    }

    private static (
        Type PatchType,
        string MethodName,
        MethodBase Target
    )[] CheckoutRobotAndUiTargets() =>
        [
            (
                typeof(CounterTapestryThickness),
                nameof(CounterTapestryThickness.Begin),
                AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin))
            ),
            (
                typeof(CounterTapestryThickness),
                nameof(CounterTapestryThickness.ScanOne),
                AccessTools.DeclaredMethod(typeof(Register), nameof(Register.ScanOne))
            ),
            (
                typeof(RobotVacLifetime),
                "DisableObstacleWrites",
                AccessTools.DeclaredMethod(typeof(RobotVac), nameof(RobotVac.Build))
            ),
            (
                typeof(RobotVacLifetime),
                "DisableObstacleWrites",
                AccessTools.DeclaredMethod(typeof(RobotVac), nameof(RobotVac.Tick))
            ),
            (
                typeof(RobotVacLifetime),
                "UseCleaningThreshold",
                AccessTools.DeclaredMethod(typeof(RobotVac), nameof(RobotVac.Toggle))
            ),
            (
                typeof(MopOrderPatches.DeliverMops),
                nameof(MopOrderPatches.DeliverMops.KeepExtraOrders),
                AccessTools.DeclaredMethod(typeof(CleanSystem), nameof(CleanSystem.DeliverMops))
            ),
            (
                typeof(LoadPatches.Detect),
                nameof(LoadPatches.Detect.ReplaceLogCheck),
                AccessTools.DeclaredMethod(typeof(CleanSystem), nameof(CleanSystem.Attach))
            ),
            (
                typeof(LoadPatches.Detect),
                nameof(LoadPatches.Detect.ReplaceLogCheck),
                AccessTools.DeclaredMethod(typeof(GachaSystem), nameof(GachaSystem.Attach))
            ),
            (
                typeof(LoadPatches.Detect),
                nameof(LoadPatches.Detect.ReplaceLogCheck),
                AccessTools.DeclaredMethod(typeof(DepthRunner), nameof(DepthRunner.Update))
            ),
        ];

    private static (Type PatchType, string MethodName, MethodBase Target)[] PerformanceTargets() =>
        [
            (
                typeof(ResourcePatches),
                nameof(ResourcePatches.PileMeshes),
                ResourcePatches.PileEmitter()
            ),
            (
                typeof(EventPatches),
                nameof(EventPatches.FitScreen),
                AccessTools.DeclaredMethod(typeof(HsUiScale), nameof(HsUiScale.FitScreen))
            ),
            (
                typeof(CardArtPatch),
                nameof(CardArtPatch.FreeCardArt),
                AccessTools.DeclaredMethod(typeof(TcgGame), nameof(TcgGame.FreeCardArt))
            ),
            (
                typeof(CardArtPatch),
                nameof(CardArtPatch.Trim),
                AccessTools.DeclaredMethod(typeof(TcgLibrary), nameof(TcgLibrary.Trim))
            ),
            (
                typeof(InteractorPatch),
                nameof(InteractorPatch.Hook),
                AccessTools.DeclaredMethod(typeof(GameInteract), nameof(GameInteract.Hook))
            ),
            (
                typeof(FurnitureSignaturePatch),
                nameof(FurnitureSignaturePatch.Refresh),
                AccessTools.DeclaredMethod(typeof(DepthPcScreen), nameof(DepthPcScreen.Refresh))
            ),
            (
                typeof(RestockBuffersPatch),
                nameof(RestockBuffersPatch.NextRestock),
                RestockBuffersPatch.Target()
            ),
        ];

    private static Func<RobotVac, string?> CompileTransformedToggle(
        MethodInfo shippingToggle,
        List<CodeInstruction> patchedInstructions
    )
    {
        MethodInfo pickTarget = AccessTools.DeclaredMethod(
            typeof(RobotVac),
            "PickTarget",
            [typeof(float)]
        );
        int pickIdx = patchedInstructions.FindIndex(i => i.Calls(pickTarget));
        var transformedThreshold = Assert.IsAssignableFrom<MethodInfo>(
            patchedInstructions[pickIdx - 1].operand
        );

        MethodInfo stubPickTarget = AccessTools.DeclaredMethod(
            typeof(TranspilerContractTests),
            nameof(StubTogglePickTarget)
        );
        MethodInfo stubLeave = AccessTools.DeclaredMethod(
            typeof(TranspilerContractTests),
            nameof(StubToggleLeave)
        );
        MethodInfo stubDepthPick = AccessTools.DeclaredMethod(
            typeof(TranspilerContractTests),
            nameof(StubDepthPick)
        );

        return PatchedMethodCompiler.Compile<Func<RobotVac, string?>>(
            shippingToggle,
            definition =>
                ReplaceToggleSeams(
                    definition,
                    transformedThreshold,
                    stubPickTarget,
                    stubLeave,
                    stubDepthPick
                )
        );
    }

    private static void ReplaceToggleSeams(
        DynamicMethodDefinition dmd,
        MethodInfo transformedThreshold,
        MethodInfo stubPickTarget,
        MethodInfo stubLeave,
        MethodInfo stubDepthPick
    )
    {
        Mono.Cecil.MethodReference importedPick = dmd.Module.ImportReference(stubPickTarget);
        Mono.Cecil.MethodReference importedLeave = dmd.Module.ImportReference(stubLeave);
        Mono.Cecil.MethodReference importedDepthPick = dmd.Module.ImportReference(stubDepthPick);

        foreach (Mono.Cecil.Cil.Instruction instruction in dmd.Definition.Body.Instructions)
        {
            if (instruction.OpCode == Mono.Cecil.Cil.OpCodes.Ldc_R4 && instruction.Operand is 0.02f)
            {
                instruction.OpCode = Mono.Cecil.Cil.OpCodes.Call;
                instruction.Operand = dmd.Module.ImportReference(transformedThreshold);
            }
            else if (instruction.Operand is Mono.Cecil.MethodReference target)
            {
                if (string.Equals(target.Name, "PickTarget", StringComparison.Ordinal))
                {
                    instruction.Operand = importedPick;
                }
                else if (string.Equals(target.Name, "Leave", StringComparison.Ordinal))
                {
                    instruction.Operand = importedLeave;
                }
                else if (
                    string.Equals(target.DeclaringType.Name, "DepthGame", StringComparison.Ordinal)
                    && string.Equals(target.Name, "Pick", StringComparison.Ordinal)
                )
                {
                    instruction.Operand = importedDepthPick;
                }
            }
        }
    }

    private static bool StubTogglePickTarget(RobotVac _, float minDirty)
    {
        s_observedToggleThreshold = minDirty;
        return s_toggleFloorDirt >= minDirty;
    }

    private static void StubToggleLeave(RobotVac _) => s_toggleLeaveCalled = true;

    private static string StubDepthPick(string en, string _) => en;
}
