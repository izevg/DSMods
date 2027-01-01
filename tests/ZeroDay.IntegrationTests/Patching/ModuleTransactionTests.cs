using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ModuleTransactionTests
{
    private const string Foreign = "test.module-transaction.foreign";
    private const string Fault = "synthetic module fault";

    public static IEnumerable<object[]> ModuleFaults =>
        from module in ZeroDayModules.Create()
        from point in Enum.GetValues<FaultPoint>()
        select new object[] { module.Id, point };

    [Theory]
    [MemberData(nameof(ModuleFaults))]
    public void FaultingModuleRemovesItsOwnerAndKeepsTheForeignPatch(
        string moduleId,
        FaultPoint point
    )
    {
        IModModule module = ZeroDayModules
            .Create()
            .Single(item => string.Equals(item.Id, moduleId, StringComparison.Ordinal));
        string owner = PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id);
        using var compilation = new ManagedPatchCompilation();
        using var scope = new TeardownScope();
        Func<int> previousMemory = CardArtPatch.ReadSystemMemoryMiB;
        scope.Register(() => CardArtPatch.ReadSystemMemoryMiB = previousMemory);
        CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
        PatchPlan plan = SelectPlan(module.CreatePatchPlan(), point);
        List<MethodBase> targets = plan.Capture()
            .Select(static patch => patch.Original)
            .Distinct()
            .ToList();
        using var foreign = new ExactPatchScope(Foreign);
        foreign.Patch(
            targets[0],
            postfix: new HarmonyMethod(typeof(ModuleTransactionTests), nameof(ForeignPostfix))
        );

        var failure = Record.Exception(() => InstallFaulting(owner, plan, module, point));
        Dictionary<MethodBase, string[]> survivors = targets.ToDictionary(
            static target => target,
            ReadOwners
        );

        Assert.NotNull(failure);
        Assert.Contains(Fault, failure.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            nameof(PatchRollbackException),
            failure.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal([Foreign], survivors[targets[0]]);
        Assert.DoesNotContain(
            survivors.Values.SelectMany(static owners => owners),
            installed => string.Equals(installed, owner, StringComparison.Ordinal)
        );
    }

    private static PatchPlan SelectPlan(PatchPlan complete, FaultPoint point)
    {
        if (point == FaultPoint.Activation)
        {
            return complete;
        }

        PatchPlan.PatchTarget[] targets = complete.Capture();
        var plan = new PatchPlan();
        var first = targets[0];
        plan.Patch(first.Original, first.Prefix, first.Postfix, first.Transpiler, first.Finalizer);
        if (point == FaultPoint.LaterTranspiler)
        {
            MethodBase later = targets.First(target => target.Original != first.Original).Original;
            plan.Transpile(later, FailTranspiler);
        }

        return plan;
    }

    private static void InstallFaulting(
        string owner,
        PatchPlan plan,
        IModModule module,
        FaultPoint point
    )
    {
        using PatchLease lease = PatchInstaller.Install(
            owner,
            plan,
            scope =>
            {
                if (point == FaultPoint.Activation)
                {
                    module.Activate(scope);
                }

                throw new InvalidOperationException(Fault);
            }
        );
    }

    private static string[] ReadOwners(MethodBase target) =>
        Harmony.GetPatchInfo(target)?.Owners.ToArray() ?? [];

    private static void ForeignPostfix() { }

    private static IEnumerable<CodeInstruction> FailTranspiler() =>
        throw new InvalidOperationException(Fault);

    public enum FaultPoint
    {
        FirstPatch,
        LaterTranspiler,
        Activation,
    }
}
