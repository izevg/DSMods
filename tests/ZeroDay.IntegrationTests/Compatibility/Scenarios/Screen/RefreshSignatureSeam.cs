using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop.UI.Depth;
using Hshop.UI.ViewModels.Depth;
using UnityEngine.UIElements;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class RefreshSignatureSeam
{
    internal const string Expected = "<provider-row|visual-signature>";

    internal static IEnumerable<CodeInstruction> KeepSignature(
        IEnumerable<CodeInstruction> incoming,
        ILGenerator generator
    )
    {
        List<CodeInstruction> body = incoming.ToList();
        int append = body.FindIndex(instruction =>
            instruction.Calls(
                AccessTools.DeclaredMethod(typeof(DepthPcScreen), nameof(DepthPcScreen.SigChildren))
            )
        );
        MethodInfo startSignature = AccessTools.DeclaredMethod(
            typeof(FurnitureSignaturePatch),
            "StartSignature"
        );
        MethodInfo finishSignature = AccessTools.DeclaredMethod(
            typeof(FurnitureSignaturePatch),
            "FinishSignature"
        );
        int allocate = body.FindIndex(instruction =>
            instruction.Calls(startSignature)
            || instruction.operand is ConstructorInfo ctor
                && ctor.DeclaringType == typeof(StringBuilder)
        );
        Assert.True(allocate >= 0 && append > allocate);
        bool local = body[allocate].Calls(startSignature);
        int finish = append + (local ? 3 : 2);
        Assert.True(!local || body[finish].Calls(finishSignature));
        var done = generator.DefineLabel();
        var ret = new CodeInstruction(OpCodes.Ret);
        PatchInstructions.AddLabel(ret, done);
        return
        [
            new(OpCodes.Ldarg_0),
            new(OpCodes.Call, AccessTools.DeclaredPropertyGetter(typeof(DepthPcScreen), "M")),
            new(OpCodes.Brfalse, done),
            .. body.Skip(allocate - (local ? 1 : 0))
                .Take(2 + (local ? 1 : 0))
                .Select(CloneInstruction),
            new(OpCodes.Ldnull),
            CloneInstruction(body[append - 1]),
            PatchInstructions.Call(AppendVisual),
            .. body.Skip(append + 1).Take(finish - append).Select(CloneInstruction),
            new(OpCodes.Ldarg_0),
            PatchInstructions.Call(Record),
            ret,
        ];
    }

    private static CodeInstruction CloneInstruction(CodeInstruction code) =>
        new(code.opcode, code.operand);

    private static void AppendVisual(VisualElement? _, StringBuilder builder) =>
        builder.Append(Expected);

    private static void Record(string signature, DepthPcScreen screen) =>
        screen.lastKey = signature;

    internal sealed class Model : IDepthPcModel
    {
        public int Revision => 29;
        public long Money => 0;
        public IFurnitureShopModel Furniture => throw new NotSupportedException();
        public IStaffScreenModel Staff => throw new NotSupportedException();
        public IStockListModel Stock => throw new NotSupportedException();
        public IShopLevelModel Level => throw new NotSupportedException();
        public IUpkeepModel Upkeep => throw new NotSupportedException();
    }
}
