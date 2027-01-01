using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

internal static class CounterTapestryThickness
{
    private static readonly MethodInfo Size = AccessTools.DeclaredMethod(
        typeof(ProductFormats),
        nameof(ProductFormats.Size),
        [typeof(ProductFormat)]
    );
    private static readonly MethodInfo Format = AccessTools.PropertyGetter(
        typeof(Product),
        nameof(Product.Format)
    );
    private static readonly FieldInfo Depth = AccessTools.DeclaredField(
        typeof(Vector3),
        nameof(Vector3.z)
    );
    private static readonly MethodInfo Clamp = AccessTools.DeclaredMethod(
        typeof(Mathf),
        nameof(Mathf.Clamp),
        [typeof(float), typeof(float), typeof(float)]
    );

    internal static float BeginThickness(Product product, float incoming, int column = 0) =>
        TapestryCheckout.BeginThickness(product, incoming, column);

    internal static float ScanThickness(float incoming, CounterItem item)
    {
        if (
            !CounterTapestryModule.CanPatch
            || item == null
            || item.register?.Session is not { } session
        )
        {
            return incoming;
        }

        bool staged = CounterTapestryVisual.IsStaged(item.product, item.register, session);
        if (staged)
        {
            TapestryCheckout.TrackRolledScan(item);
        }
        else
        {
            CounterTapestryVisual.RestoreUnrolledVisual(item.product, item.register, session);
        }

        return CheckoutRollAdvance.Resolve(incoming, 0.06f, staged).Thickness;
    }

    internal static IEnumerable<CodeInstruction> Begin(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            CounterTapestryModule.Admission,
            nameof(Begin),
            RewriteBegin
        );

    private static List<CodeInstruction> RewriteBegin(List<CodeInstruction> code)
    {
        int z = FindClampedDepth(code, 0.08f);
        PatchInstructions.Require(
            z >= 2 && code[z - 1].Calls(Size) && code[z - 2].Calls(Format),
            "Register.Begin checkout thickness expression"
        );

        PatchInstructions.RequireStraightLine(code, z - 2, z + 3, "Register.Begin thickness");
        int heights = PatchInstructions.RequireSingle(
            code,
            static instruction => instruction.opcode == OpCodes.Ldelem_R4,
            "Register.Begin column height read"
        );
        PatchInstructions.Require(
            heights > z + 4 && code[heights - 2].LoadsLocal() && code[heights - 1].LoadsLocal(),
            "Register.Begin column index"
        );
        CodeInstruction index = code[heights - 1];
        TrackDrop(code);
        PatchInstructions.InsertBefore(
            code,
            z + 1,
            new CodeInstruction(index.opcode, index.operand),
            PatchInstructions.Call(BeginThickness)
        );
        PatchInstructions.InsertBefore(code, z - 2, new CodeInstruction(OpCodes.Dup));
        return code;
    }

    private static void TrackDrop(List<CodeInstruction> code)
    {
        MethodInfo go = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go));
        int drop = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.Calls(go),
            "Register.Begin counter drop"
        );
        PatchInstructions.Require(
            code[drop + 1].opcode == OpCodes.Pop,
            "Register.Begin native drop return"
        );
        code[drop].ReplaceWithCall(TapestryCheckout.BeginDrop);
    }

    internal static IEnumerable<CodeInstruction> ScanOne(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            CounterTapestryModule.Admission,
            nameof(ScanOne),
            RewriteScanOne
        );

    private static List<CodeInstruction> RewriteScanOne(List<CodeInstruction> code)
    {
        int z = FindClampedDepth(code, 0.06f);
        int size = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.Calls(Size),
            "Register.ScanOne Size"
        );
        PatchInstructions.Require(
            size >= 2
                && size + 1 < z - 1
                && code[z - 1].opcode == OpCodes.Ldloc_1
                && IsSizeComputation(code, size),
            "Register.ScanOne checkout thickness expression"
        );

        PatchInstructions.RequireStraightLine(code, size - 2, size + 1, "Register.ScanOne Size");
        PatchInstructions.RequireStraightLine(code, z - 1, z + 3, "Register.ScanOne thickness");
        TrackBagging(code, z);
        PatchInstructions.InsertBefore(
            code,
            z + 1,
            new CodeInstruction(OpCodes.Ldarg_1),
            PatchInstructions.Call(ScanThickness)
        );
        return code;
    }

    private static void TrackBagging(List<CodeInstruction> code, int depth)
    {
        FieldInfo height = AccessTools.DeclaredField(
            typeof(Register),
            nameof(Register.baggedHeight)
        );
        MethodInfo go = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go));
        int store = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.StoresField(height),
            "Register.ScanOne bag height store"
        );
        int launch = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.Calls(go),
            "Register.ScanOne bag motion"
        );
        PatchInstructions.Require(
            store == depth + 7
                && code[depth + 4].LoadsConstant(0.001f)
                && code[depth + 5].opcode == OpCodes.Add
                && code[depth + 6].opcode == OpCodes.Add
                && code[depth - 2].LoadsField(height)
                && code[depth - 5].opcode == OpCodes.Stloc_2
                && code[store + 2].opcode == OpCodes.Ldloc_2
                && launch > store
                && code[launch + 1].opcode == OpCodes.Pop,
            "Register.ScanOne bag advance and launch"
        );
        code[store].ReplaceWithCall(TapestryCheckout.AdvanceBagHeight);
        PatchInstructions.InsertBefore(
            code,
            launch + 1,
            new CodeInstruction(OpCodes.Dup),
            PatchInstructions.Call(TapestryCheckout.ConfirmBagMotion)
        );
        PatchInstructions.InsertBefore(
            code,
            store + 3,
            new CodeInstruction(OpCodes.Dup),
            PatchInstructions.Call(TapestryCheckout.TrackBagTarget)
        );
    }

    private static bool IsSizeComputation(List<CodeInstruction> code, int size) =>
        code[size - 2].opcode == OpCodes.Dup
        && code[size - 1].Calls(Format)
        && code[size + 1].opcode == OpCodes.Stloc_1;

    private static int FindClampedDepth(List<CodeInstruction> code, float upperBound)
    {
        return PatchInstructions.RequireSingle(
            code,
            (index, instruction) =>
                index + 3 < code.Count
                && instruction.LoadsField(Depth)
                && code[index + 1].LoadsConstant(0.004f)
                && code[index + 2].LoadsConstant(upperBound)
                && code[index + 3].Calls(Clamp),
            "register clamped depth"
        );
    }
}
