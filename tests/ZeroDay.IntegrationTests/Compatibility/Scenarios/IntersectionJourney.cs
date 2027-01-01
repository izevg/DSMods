using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Tcg;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class IntersectionJourney
{
    private const string Foreign = "test.customitems.synthetic.intersection";
    private const string Rebuild = "test.customitems.synthetic.rebuild";
    private const string Native = "test.customitems.intersection-managed-unity";
    private static int s_visits;
    private static bool s_vetoed;

    internal static void Verify(string method, bool foreignFirst)
    {
        MethodBase target = Target(method);
        string[] baseline = Fingerprint(target);
        using var compilation = new ManagedPatchCompilation(target);
        using var native = new ExactPatchScope(Native);
        bool hasNativeSeam = string.Equals(method, "Begin", StringComparison.Ordinal);
        if (hasNativeSeam)
        {
            native.Patch(
                target,
                transpiler: new HarmonyMethod(
                    typeof(CounterRuntimeHarness),
                    nameof(CounterRuntimeHarness.ReplaceUnityCalls)
                )
                {
                    priority = Priority.Last,
                }
            );
        }

        using var foreign = new ExactPatchScope(Foreign);
        using var cleanup = new TeardownScope();
        var local = new Stack<PatchLease>();
        string[] owners = ExpectedOwners(method);
        if (foreignFirst)
        {
            InstallForeign(foreign, target);
            InvokeForeign(compilation, method);
        }

        Dictionary<string, IModModule> modules = ZeroDayModules
            .Create()
            .ToDictionary(static module => module.Id, StringComparer.Ordinal);
        foreach (string owner in foreignFirst ? owners : owners.Reverse())
        {
            PatchLease? lease = InstallLocal(modules[owner], target);
            Assert.NotNull(lease);
            cleanup.Register(lease.Dispose);
            local.Push(lease);
        }

        if (!foreignFirst)
        {
            InstallForeign(foreign, target);
        }

        string[] surviving = hasNativeSeam ? [Foreign, Native] : [Foreign];
        string[] expected = owners
            .Select(id => PatchInstaller.GetOwner(ZeroDayPlugin.Guid, id))
            .Concat(surviving)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected, Harmony.GetPatchInfo(target).Owners.Order(StringComparer.Ordinal));
        InvokeForeign(compilation, method);
        VerifyRebuild(target, compilation, method, expected.Length);
        VerifyFailedAttemptsAndReinstall(target, compilation, method);
        while (local.TryPop(out PatchLease? lease))
        {
            lease.Dispose();
            InvokeForeign(compilation, method);
        }

        Assert.Equal(
            surviving.Order(StringComparer.Ordinal),
            Harmony.GetPatchInfo(target).Owners.Order(StringComparer.Ordinal)
        );
        foreign.Dispose();
        native.Dispose();
        Assert.Equal(baseline, Fingerprint(target));
    }

    private static void InstallForeign(ExactPatchScope scope, MethodBase target) =>
        scope.Patch(
            target,
            prefix: new HarmonyMethod(typeof(IntersectionJourney), nameof(Veto))
            {
                priority = int.MaxValue,
            },
            postfix: new HarmonyMethod(typeof(IntersectionJourney), nameof(Observe)),
            transpiler: new HarmonyMethod(typeof(IntersectionJourney), nameof(EditBody))
        );

    private static void VerifyRebuild(
        MethodBase target,
        ManagedPatchCompilation compilation,
        string method,
        int originalOwnerCount
    )
    {
        using var rebuilt = new ExactPatchScope(Rebuild);
        rebuilt.Patch(
            target,
            transpiler: new HarmonyMethod(typeof(IntersectionJourney), nameof(EditBody))
        );
        InvokeForeign(compilation, method);
        Patches shared = Harmony.GetPatchInfo(target);
        Assert.Equal(originalOwnerCount + 1, shared.Owners.Count);
        Assert.Single(
            shared.Prefixes,
            patch => string.Equals(patch.owner, Foreign, StringComparison.Ordinal)
        );
        Assert.Single(
            shared.Postfixes,
            patch => string.Equals(patch.owner, Foreign, StringComparison.Ordinal)
        );
        Assert.Single(
            shared.Transpilers,
            patch => string.Equals(patch.owner, Foreign, StringComparison.Ordinal)
        );
    }

    private static void VerifyFailedAttemptsAndReinstall(
        MethodBase target,
        ManagedPatchCompilation compilation,
        string method
    )
    {
        var valid = new PatchPlan();
        valid.Patch(
            target,
            transpiler: new HarmonyMethod(typeof(IntersectionJourney), nameof(ReinstallBody))
        );
        string[] prior = Fingerprint(target);
        var incompatible = new PatchPlan();
        incompatible.Patch(
            target,
            transpiler: new HarmonyMethod(typeof(IntersectionJourney), nameof(RejectRebuild))
        );

        var rebuildFailure = Assert.ThrowsAny<Exception>(() =>
            PatchInstaller.Install(Rebuild, incompatible, static _ => { })
        );
        Assert.Contains(
            "foreign rebuild fault",
            rebuildFailure.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(prior, Fingerprint(target));
        InvokeForeign(compilation, method);

        var activationFailure = Assert.Throws<InvalidOperationException>(() =>
            PatchInstaller.Install(
                Rebuild,
                valid,
                static _ => throw new InvalidOperationException("foreign activation fault")
            )
        );
        Assert.Equal("foreign activation fault", activationFailure.Message);
        Assert.Equal(prior, Fingerprint(target));
        InvokeForeign(compilation, method);

        using (PatchLease lease = PatchInstaller.Install(Rebuild, valid, static _ => { }))
        {
            Assert.Contains(Rebuild, Harmony.GetPatchInfo(target).Owners);
            InvokeForeign(compilation, method);
        }

        Assert.Equal(prior, Fingerprint(target));
        InvokeForeign(compilation, method);
    }

    private static string[] Fingerprint(MethodBase target)
    {
        Patches? all = Harmony.GetPatchInfo(target);
        return all is null
            ? []
            : Keys(HarmonyPatchType.Prefix, all.Prefixes)
                .Concat(Keys(HarmonyPatchType.Postfix, all.Postfixes))
                .Concat(Keys(HarmonyPatchType.Transpiler, all.Transpilers))
                .Concat(Keys(HarmonyPatchType.Finalizer, all.Finalizers))
                .Order(StringComparer.Ordinal)
                .ToArray();
    }

    private static IEnumerable<string> Keys(HarmonyPatchType kind, IEnumerable<Patch> patches) =>
        patches.Select(patch =>
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{patch.owner}|{kind}|{patch.PatchMethod.DeclaringType}|{patch.PatchMethod}|{patch.priority}|{string.Join(",", patch.before)}|{string.Join(",", patch.after)}"
            )
        );

    private static IEnumerable<CodeInstruction> ReinstallBody(
        IEnumerable<CodeInstruction> incoming
    ) => EditBody(incoming);

    private static IEnumerable<CodeInstruction> RejectRebuild() =>
        throw new InvalidOperationException("foreign rebuild fault");

    internal static PatchLease? InstallLocal(IModModule module, params MethodBase[] originals)
    {
        PatchPlan production = module.CreatePatchPlan();
        var selected = new PatchPlan(production.BindAdmission);
        PatchPlan.PatchTarget[] matches = production
            .Capture()
            .Where(target => originals.Contains(target.Original))
            .ToArray();
        if (matches.Length == 0)
        {
            return null;
        }

        foreach (PatchPlan.PatchTarget target in matches)
        {
            selected.Patch(
                target.Original,
                target.Prefix,
                target.Postfix,
                target.Transpiler,
                target.Finalizer
            );
        }

        return PatchInstaller.Install(
            PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
            selected,
            static _ => { }
        );
    }

    private static string[] ExpectedOwners(string method) =>
        method switch
        {
            "Begin" or "ScanOne" => ["CounterGoodsLayout", "CounterTapestry"],
            "Attach" => ["VisibilityUi", "NpcRobotAi"],
            "OnGameInit" => ["VisibilityUi", "ProtonPerf"],
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

    private static MethodInfo Target(string method) =>
        method switch
        {
            nameof(Register.Begin) => AccessTools.DeclaredMethod(
                typeof(Register),
                method,
                [typeof(CustomerAgent), typeof(List<Product>)]
            ),
            "ScanOne" => AccessTools.DeclaredMethod(
                typeof(Register),
                method,
                [typeof(CounterItem), typeof(bool)]
            ),
            nameof(CleanSystem.Attach) => AccessTools.DeclaredMethod(typeof(CleanSystem), method),
            "OnGameInit" => AccessTools.DeclaredMethod(typeof(TcgGame), method),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

    private static void InvokeForeign(ManagedPatchCompilation compilation, string method)
    {
        int before = s_visits;
        s_vetoed = false;
        switch (method)
        {
            case "Begin":
                Assert.False(
                    compilation.GetWrapper<Func<Register, CustomerAgent, List<Product>, bool>>()(
                        NewRegister(),
                        FakeUnityObject.CreateLive<CustomerAgent>(),
                        []
                    )
                );
                break;
            case "ScanOne":
                Assert.Equal(
                    0,
                    compilation.GetWrapper<Func<Register, CounterItem, bool, int>>()(
                        NewRegister(),
                        FakeUnityObject.CreateLive<CounterItem>(),
                        false
                    )
                );
                break;
            case "Attach":
                compilation.GetWrapper<Action<CleanSystem, ShopGame, DepthGame>>()(
                    FakeUnityObject.CreateLive<CleanSystem>(),
                    FakeUnityObject.CreateLive<ShopGame>(),
                    FakeUnityObject.CreateLive<DepthGame>()
                );
                break;
            case "OnGameInit":
                compilation.GetWrapper<Action<ShopGame, SaveData?>>()(
                    FakeUnityObject.CreateLive<ShopGame>(),
                    null
                );
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(method));
        }

        Assert.Equal(before + 1, s_visits);
        Assert.True(s_vetoed);
    }

    private static Register NewRegister() =>
        (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

    private static bool Veto() => false;

    private static void Observe(bool __runOriginal)
    {
        s_visits++;
        s_vetoed = !__runOriginal;
    }

    private static IEnumerable<CodeInstruction> EditBody(IEnumerable<CodeInstruction> body)
    {
        yield return new CodeInstruction(OpCodes.Nop);
        foreach (CodeInstruction instruction in body)
        {
            yield return instruction;
        }
    }
}
