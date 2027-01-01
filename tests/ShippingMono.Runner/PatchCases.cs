using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;

internal static class PatchCases
{
    private const string Foreign = "shipping.runner.foreign";
    private const string Own = "shipping.runner.local";
    private static readonly MethodInfo Original = AccessTools.DeclaredMethod(
        typeof(PatchCases),
        nameof(Body)
    );
    private static readonly MethodInfo Later = AccessTools.DeclaredMethod(
        typeof(PatchCases),
        nameof(Second)
    );

    internal static void Run(string name)
    {
        var foreign = new Harmony(Foreign);
        var local = new Harmony(Own);
        if (string.Equals(name, "patch-uncertain-owner", StringComparison.Ordinal))
        {
            RefuseSharedMethodRollback(foreign);
            return;
        }

        try
        {
            switch (name)
            {
                case "patch-local-first":
                    local.Patch(
                        Original,
                        postfix: new HarmonyMethod(typeof(PatchCases), nameof(AddLocal))
                    );
                    AddForeignOwner(foreign);
                    ExerciseExactUnpatch(local);
                    return;
                case "patch-foreign-first":
                    AddForeignOwner(foreign);
                    local.Patch(
                        Original,
                        postfix: new HarmonyMethod(typeof(PatchCases), nameof(AddLocal))
                    );
                    ExerciseExactUnpatch(local);
                    return;
                case "patch-transpiler-fault":
                    AddForeignOwner(foreign);
                    ExerciseTransaction();
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown patch case");
            }
        }
        finally
        {
            foreach (MethodBase method in local.GetPatchedMethods().ToArray())
            {
                local.Unpatch(method, HarmonyPatchType.All, Own);
            }
            foreign.Unpatch(Original, HarmonyPatchType.All, Foreign);
        }
    }

    private static void AddForeignOwner(Harmony harmony) =>
        harmony.Patch(
            Original,
            postfix: new HarmonyMethod(typeof(PatchCases), nameof(AddExternal))
        );

    private static void ExerciseExactUnpatch(Harmony local)
    {
        Program.Require(Body(1) == 113, "both shipping postfixes execute");
        local.Unpatch(Original, HarmonyPatchType.All, Own);
        Program.Require(Body(1) == 103, "exact owner unpatch leaves the foreign detour");
        RequireForeignOnly();
    }

    private static void ExerciseTransaction()
    {
        var plan = new PatchPlan();
        plan.Patch(Original, postfix: new HarmonyMethod(typeof(PatchCases), nameof(AddLocal)));
        plan.Transpile(Later, ThrowingTranspiler);
        bool faulted = false;
        try
        {
            using PatchLease lease = PatchInstaller.Install(Own, plan, _ => { });
        }
        catch (Exception error) when (error.ToString().Contains("shipping-runner-transpiler-fault"))
        {
            faulted = true;
        }

        Program.Require(faulted, "the throwing transpiler failed installation");
        Program.Require(
            Body(1) == 103 && Second(1) == 3,
            "shipping detours recovered after the failed transaction"
        );
        Program.Require(
            Harmony.GetPatchInfo(Later)?.Owners.Contains(Own) != true,
            "throwing transpiler owner removed"
        );
        RequireForeignOnly();

        var retry = new PatchPlan();
        retry.Patch(Original, postfix: new HarmonyMethod(typeof(PatchCases), nameof(AddLocal)));
        using (PatchLease lease = PatchInstaller.Install(Own, retry, _ => { }))
        {
            Program.Require(Body(1) == 113, "reinstalled owner executes");
        }

        Program.Require(Body(1) == 103, "foreign detour executes after retry rollback");
    }

    private static void RefuseSharedMethodRollback(Harmony foreign)
    {
        var plan = new PatchPlan();
        var method = new HarmonyMethod(typeof(PatchCases), nameof(AddLocal));
        plan.Patch(Original, postfix: method);
        bool quarantined = false;
        try
        {
            using PatchLease lease = PatchInstaller.Install(
                Own,
                plan,
                _ =>
                {
                    foreign.Patch(Original, postfix: method);
                }
            );
        }
        catch (PatchRollbackException)
        {
            quarantined = true;
        }

        Program.Require(quarantined, "unproved exclusive ownership is quarantined");
        Program.Require(
            PatchInspector.HasForeignPatches(Original, "shipping.runner.local"),
            "inspector finds the competing exact owner"
        );
        Program.Require(
            !PatchInspector.HasForeignPatches(Original, "shipping.runner"),
            "inspector excludes only the mod's namespace"
        );
        Program.Require(
            Harmony.GetPatchInfo(Original).Owners.Contains(Foreign),
            "refusal preserved foreign owner metadata"
        );
        // Deliberately keep the quarantined wrapper in this one-shot process.
    }

    private static void RequireForeignOnly() =>
        Program.Require(
            Harmony.GetPatchInfo(Original).Owners.SequenceEqual(new[] { Foreign }),
            "only the foreign owner remains"
        );

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Body(int value) => value + 2;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Second(int value) => value + 2;

    private static void AddLocal(ref int __result) => __result += 10;

    private static void AddExternal(ref int __result) => __result += 100;

    private static IEnumerable<CodeInstruction> ThrowingTranspiler(
        IEnumerable<CodeInstruction> _
    ) => throw new InvalidOperationException("shipping-runner-transpiler-fault");
}
