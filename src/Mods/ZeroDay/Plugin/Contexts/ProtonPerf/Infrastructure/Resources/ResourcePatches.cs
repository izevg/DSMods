using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Ownership;
using HarmonyLib;
using Hshop.Game.Gacha;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class ResourcePatches
{
    internal static MethodInfo PileEmitter()
    {
        return AccessTools
                .GetDeclaredMethods(typeof(GachaMachine))
                .Find(static method =>
                    method.Name.StartsWith("<BuildPile>g__Emit|", StringComparison.Ordinal)
                )
            ?? throw new MissingMethodException(nameof(GachaMachine), "BuildPile.Emit");
    }

    internal static IEnumerable<CodeInstruction> PileMeshes(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(ResourcePatches) + "." + nameof(PileMeshes),
            RewritePileMeshes
        );

    private static List<CodeInstruction> RewritePileMeshes(List<CodeInstruction> code)
    {
        int mesh = PatchInstructions.RequireSingle(
            code,
            static instruction =>
                instruction.opcode == OpCodes.Newobj
                && instruction.operand is ConstructorInfo constructor
                && constructor.DeclaringType == typeof(Mesh),
            "GachaMachine.BuildPile.Emit mesh creation"
        );
        code[mesh].ReplaceWithCall(CreatePileMesh);
        PatchInstructions.InsertBefore(code, mesh, new CodeInstruction(OpCodes.Ldarg_0));
        return code;
    }

    internal static void GradeCreated(
        Volume __result,
        bool __runOriginal,
        MethodBase __originalMethod
    )
    {
        if (
            ProtonPerfModule.CanPatch
            && __runOriginal
            && __result != null
            && __result.sharedProfile != null
            && !PatchInspector.HasForeignPatches(__originalMethod, ZeroDayPlugin.Guid)
        )
        {
            __result.gameObject.AddComponent<ProfileOwner>().Own(__result);
        }
    }

    private static Mesh CreatePileMesh(GachaMachine machine)
    {
        if (!ProtonPerfModule.CanPatch)
        {
            return new Mesh();
        }

        GameObject pile = machine.pile.gameObject;
        if (!pile.TryGetComponent(out MeshLifetime owner))
        {
            owner = pile.AddComponent<MeshLifetime>();
        }

        return owner.CreateMesh();
    }
}
