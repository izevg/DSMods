using System;
using System.Reflection;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using HarmonyLib;
using Hshop.Game.Cleaning;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using UnityEngine;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class ShippingRobotSkip
{
    private static readonly Lazy<Action<RobotVac, Vector3>> Skip = new(
        CompileShippingRobotSkipWithControlledClock
    );

    internal static void Invoke(RobotVac robot, Vector3 position) => Skip.Value(robot, position);

    /// <summary>
    /// Compiles the verbatim shipping Hshop.Game.Cleaning.RobotVac.Skip(Vector3) IL,
    /// substituting ONLY the native Unity ECall UnityEngine.Time.get_time() with our
    /// controlled clock so shipping grid lookup, PlanSpace.FromUnity, DirtGrid.CellOf,
    /// block-key calculation, and skip[key] = time + 60f execute unmodified on .NET 8.
    /// </summary>
    private static Action<RobotVac, Vector3> CompileShippingRobotSkipWithControlledClock()
    {
        MethodInfo shippingSkip =
            AccessTools.DeclaredMethod(typeof(RobotVac), "Skip", [typeof(Vector3)])
            ?? throw new MissingMethodException(typeof(RobotVac).FullName, "Skip");
        MethodInfo clockGetter =
            AccessTools.DeclaredMethod(typeof(ShippingRobotSkip), nameof(ReadClockSeconds))
            ?? throw new MissingMethodException(
                typeof(ShippingRobotSkip).FullName,
                nameof(ReadClockSeconds)
            );

        return PatchedMethodCompiler.Compile<Action<RobotVac, Vector3>>(
            shippingSkip,
            definition => ReplaceNativeClock(definition, clockGetter)
        );
    }

    private static void ReplaceNativeClock(DynamicMethodDefinition dmd, MethodInfo clockGetter)
    {
        Mono.Cecil.MethodReference importedClock = dmd.Module.ImportReference(clockGetter);
        int replaced = 0;

        foreach (Instruction instruction in dmd.Definition.Body.Instructions)
        {
            if (
                instruction.Operand is Mono.Cecil.MethodReference target
                && string.Equals(
                    target.DeclaringType.FullName,
                    "UnityEngine.Time",
                    StringComparison.Ordinal
                )
                && string.Equals(target.Name, "get_time", StringComparison.Ordinal)
            )
            {
                instruction.Operand = importedClock;
                replaced++;
            }
        }

        if (replaced != 1)
        {
            throw new InvalidOperationException(
                $"Expected exactly 1 UnityEngine.Time.get_time() call in shipping RobotVac.Skip, found {replaced}."
            );
        }
    }

    private static float ReadClockSeconds() => RobotWorld.Current.TimeSeconds;
}
