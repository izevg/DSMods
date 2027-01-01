using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class LoadedSessionContractTests
{
    private static ShopGame? s_runningShop;
    private static bool? s_restoredSidecars;

    [Theory]
    [InlineData(true, "Unrelated localized log entry")]
    [InlineData(false, "Loaded day 7 from a previous session")]
    public void ShippingDepthStartupUsesTheCurrentInitStepsSaveInsteadOfItsLog(
        bool load,
        string unrelatedLog
    )
    {
        using var world = new ExactPatchScope("tests.depth.native-scene");
        var game = FakeUnityObject.CreateLive<ShopGame>();
        var state = new GameState();
        game.state = state;
        FakeUnityObject.SetField(
            game,
            nameof(ShopGame.log),
            new List<(float, string)> { (0f, unrelatedLog) }
        );
        SaveData? snapshot = load ? new SaveData { savedAt = "2026-12-30 16:34:01" } : null;
        MethodInfo update = AccessTools.DeclaredMethod(typeof(DepthRunner), "Update");
        world.Patch(
            update,
            transpiler: new HarmonyMethod(
                typeof(LoadedSessionContractTests),
                nameof(ReplaceSceneCalls)
            )
        );
        using PatchLease installed = VisibilityPatchFixture.Install(
            AccessTools.DeclaredMethod(typeof(ShopGame), nameof(ShopGame.InitSteps)),
            update
        );
        DepthRunner runner = FakeUnityObject.CreateLive<DepthRunner>();

        bool? restored = StartDepth(
            game,
            state,
            snapshot,
            update.CreateDelegate<Action<DepthRunner>>(),
            runner
        );

        Assert.Equal(load, restored);
    }

    private static bool? StartDepth(
        ShopGame game,
        GameState state,
        SaveData? save,
        Action<DepthRunner> update,
        DepthRunner runner
    )
    {
        s_runningShop = game;
        try
        {
            _ = game.InitSteps(FakeUnityObject.CreateLive<GameConfig>(), state, save);
            update(runner);
            return s_restoredSidecars;
        }
        finally
        {
            s_runningShop = null;
            s_restoredSidecars = null;
        }
    }

    private static IEnumerable<CodeInstruction> ReplaceSceneCalls(
        IEnumerable<CodeInstruction> source
    )
    {
        List<CodeInstruction> body = PatchInstructions.Copy(source);
        MethodInfo dispose = AccessTools.DeclaredMethod(
            typeof(IDisposable),
            nameof(IDisposable.Dispose)
        );
        int timing = PatchInstructions.RequireSingle(
            body,
            (index, instruction) =>
                index + 1 < body.Count
                && instruction.opcode == OpCodes.Constrained
                && Equals(instruction.operand, typeof(HsSlowLog.Timed))
                && body[index + 1].Calls(dispose),
            "DepthRunner timing log"
        );
        body[timing].opcode = OpCodes.Nop;
        body[timing].operand = null;
        body[timing + 1].opcode = OpCodes.Pop;
        body[timing + 1].operand = null;
        return body.Select(instruction =>
        {
            string? replacement = instruction.operand is MethodInfo method
                ? (method.DeclaringType, method.Name) switch
                {
                    ({ } owner, "get_Off") when owner == typeof(DepthRunner) => nameof(DepthOff),
                    ({ } owner, "get_Instance") when owner == typeof(ShopGame) => nameof(
                        RunningShop
                    ),
                    ({ } owner, nameof(Component.GetComponent)) when owner == typeof(Component) =>
                        nameof(AbsentDepth),
                    ({ } owner, "get_gameObject") when owner == typeof(Component) => nameof(RootOf),
                    ({ } owner, nameof(GameObject.AddComponent)) when owner == typeof(GameObject) =>
                        nameof(AddDepth),
                    ({ } owner, nameof(DepthGame.Attach)) when owner == typeof(DepthGame) => nameof(
                        ObserveSidecars
                    ),
                    _ => null,
                }
                : null;
            return replacement is null
                ? instruction
                : new CodeInstruction(instruction)
                {
                    opcode = OpCodes.Call,
                    operand = AccessTools.DeclaredMethod(
                        typeof(LoadedSessionContractTests),
                        replacement
                    ),
                };
        });
    }

    private static bool DepthOff() => false;

    private static ShopGame RunningShop() =>
        s_runningShop
        ?? throw new InvalidOperationException("The startup fixture owns the running shop.");

    private static DepthGame? AbsentDepth(Component source) =>
        source is ShopGame
            ? null
            : throw new InvalidOperationException("Expected a shop component.");

    private static GameObject RootOf(Component component) =>
        component is ShopGame
            ? FakeUnityObject.CreateLive<GameObject>()
            : throw new InvalidOperationException(
                "Only the shop root can receive a depth component."
            );

    private static DepthGame AddDepth(GameObject root) =>
        root != null
            ? FakeUnityObject.CreateLive<DepthGame>()
            : throw new InvalidOperationException(
                "A live root is required to attach the depth layer."
            );

    private static void ObserveSidecars(DepthGame sidecars, ShopGame game, bool loaded)
    {
        if (sidecars != null && ReferenceEquals(game, s_runningShop))
        {
            s_restoredSidecars = loaded;
        }
    }
}
