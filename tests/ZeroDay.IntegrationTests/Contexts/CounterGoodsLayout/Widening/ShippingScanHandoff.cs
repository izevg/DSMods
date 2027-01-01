using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using HarmonyLib;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal sealed class ShippingScanHandoff : IDisposable
{
    private static readonly Type Layout = typeof(CounterGoodsLayoutModule);
    private static readonly MethodInfo Target = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.ScanOne)
    );
    private readonly ExactPatchScope _seams = new("tests.widened-checkout.seams");
    private readonly ExactPatchScope _native = new("tests.widened-checkout.native");
    private readonly ManagedPatchCompilation _compiled;
    private readonly PatchLease? _layout;
    private readonly PatchLease? _tapestry;
    private readonly Func<Register, CounterItem, bool, int> _scan;

    internal ShippingScanHandoff()
    {
        var unity = new HarmonyMethod(
            typeof(CounterRuntimeHarness),
            nameof(CounterRuntimeHarness.ReplaceUnityCalls)
        );
        var handoff = new HarmonyMethod(
            typeof(ShippingScanHandoff),
            nameof(ReplaceHandoffUnityCalls)
        );
        _seams.Patch(
            AccessTools.DeclaredMethod(
                typeof(CounterMoveAdapter),
                nameof(CounterMoveAdapter.CaptureMotion)
            ),
            transpiler: handoff
        );
        foreach (string name in new[] { "StopAtScan", "GoAtScan", "ReconcileScan" })
        {
            _seams.Patch(AccessTools.DeclaredMethod(Layout, name), transpiler: handoff);
        }

        _seams.Patch(
            AccessTools.DeclaredMethod(
                typeof(TapestryCheckout),
                nameof(TapestryCheckout.ConfirmBagMotion)
            ),
            transpiler: unity
        );
        _compiled = new ManagedPatchCompilation(Target);
        _layout = IntersectionJourney.InstallLocal(new CounterGoodsLayoutModule(), Target);
        _tapestry = IntersectionJourney.InstallLocal(new CounterTapestryModule(), Target);
        _native.Patch(
            Target,
            transpiler: new HarmonyMethod(typeof(ShippingScanHandoff), nameof(PrepareShippingScan))
            {
                priority = Priority.Last,
            }
        );
        _scan = _compiled.GetWrapper<Func<Register, CounterItem, bool, int>>();
    }

    internal void Scan(Register register, CounterItem item) =>
        Assert.True(_scan(register, item, false) >= 0);

    private static IEnumerable<CodeInstruction> PrepareShippingScan(
        IEnumerable<CodeInstruction> instructions
    )
    {
        var body = instructions.ToArray();
        var calls = body.Select(instruction => instruction.operand).OfType<MethodInfo>().ToArray();
        Assert.Single(
            calls,
            method =>
                method.DeclaringType == Layout
                && string.Equals(method.Name, "StopAtScan", StringComparison.Ordinal)
        );
        Assert.Single(
            calls,
            method =>
                method.DeclaringType == Layout
                && string.Equals(method.Name, "GoAtScan", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            calls,
            method =>
                method.DeclaringType == typeof(CounterMove)
                && method.Name is nameof(CounterMove.Stop) or nameof(CounterMove.Go)
        );
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(body))
        {
            if (instruction.operand is MethodInfo { Name: "Beep" })
            {
                instruction.ReplaceWithCall(Beep);
            }

            yield return instruction;
        }
    }

    private static IEnumerable<CodeInstruction> ReplaceHandoffUnityCalls(
        IEnumerable<CodeInstruction> instructions
    )
    {
        foreach (
            CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(instructions)
        )
        {
            if (
                instruction.operand is MethodInfo capture
                && capture.DeclaringType == typeof(CounterMoveAdapter)
                && capture.Name is nameof(CounterMoveAdapter.CaptureMove)
            )
            {
                instruction.ReplaceWithCall(CaptureMove);
            }

            if (
                instruction.operand is MethodInfo method
                && method.DeclaringType == typeof(RegisterGoods)
            )
            {
                switch (method.Name)
                {
                    case nameof(RegisterGoods.StopAtScan):
                        instruction.ReplaceWithCall(CounterRuntimeHarness.InvokeStopAtScan);
                        break;
                    case nameof(RegisterGoods.HasLayoutMotion):
                        instruction.ReplaceWithCall(HasLayoutMotion);
                        break;
                    case nameof(RegisterGoods.Scan):
                        instruction.ReplaceWithCall(CounterRuntimeHarness.InvokeScan);
                        break;
                    case nameof(RegisterGoods.Clear):
                        instruction.ReplaceWithCall(CounterRuntimeHarness.InvokeClear);
                        break;
                }
            }

            yield return instruction;
        }
    }

    private static CounterMoveAdapter.MotionIdentity CaptureMove(GameObject go) =>
        CounterRuntimeHarness.GetCompiled<Func<GameObject, CounterMoveAdapter.MotionIdentity>>(
            typeof(CounterMoveAdapter),
            nameof(CounterMoveAdapter.CaptureMove),
            [typeof(GameObject)]
        )(go);

    private static bool HasLayoutMotion(Register register, CounterItem item) =>
        CounterRuntimeHarness.GetCompiled<Func<Register, CounterItem, bool>>(
            typeof(RegisterGoods),
            nameof(RegisterGoods.HasLayoutMotion),
            [typeof(Register), typeof(CounterItem)]
        )(register, item);

    private static void Beep(ShopGame game, Register register) { }

    public void Dispose()
    {
        _native.Dispose();
        _tapestry?.Dispose();
        _layout?.Dispose();
        _compiled.Dispose();
        _seams.Dispose();
    }
}
