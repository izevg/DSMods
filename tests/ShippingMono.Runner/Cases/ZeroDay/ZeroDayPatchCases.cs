using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop.Game;

internal static class ZeroDayPatchCases
{
    private const string Guid = "com.dojinshishop.zeroday";

    internal static void InstallAllModules(string refs, string root)
    {
        Program.VerifyPath(typeof(UnityEngine.Object).Assembly, root, MonoGameFixture.CoreModule);
        Program.VerifyPath(
            Assembly.Load("UnityEngine.IMGUIModule"),
            root,
            MonoGameFixture.ImguiModule
        );
        var expected = new (string Id, int Registrations)[]
        {
            ("CounterGoodsLayout", 12),
            ("CounterTapestry", 9),
            ("FloorPlanSafeAreas", 2),
            ("NpcRobotAi", 57),
            ("ProtonPerf", 41),
            ("VisibilityUi", 32),
            ("VisualRendering", 43),
        };
        var modules =
            (IReadOnlyList<IModModule>)
                Assembly
                    .Load("DojinshiShop.ZeroDay")
                    .GetType("DojinshiShop.ZeroDay.ZeroDayModules", throwOnError: true)
                    .GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, null);
        Program.Require(
            modules.Select(module => module.Id).SequenceEqual(expected.Select(row => row.Id)),
            "all seven ZeroDay modules in production order"
        );

        var leases = new List<PatchLease>();
        using (var cleanup = new TeardownScope())
        {
            foreach (
                (IModModule module, int registrations) in modules.Zip(
                    expected,
                    (module, row) => (module, row.Registrations)
                )
            )
            {
                string owner = PatchInstaller.GetOwner(Guid, module.Id);
                // The patch transaction is Unity-free. Module activation can subscribe to Unity events.
                PatchLease lease = PatchInstaller.Install(
                    owner,
                    module.CreatePatchPlan(),
                    _ => { }
                );
                cleanup.Register(() =>
                {
                    lease.Dispose();
                    Program.Require(
                        !new Harmony(owner).GetPatchedMethods().Any(),
                        $"unpatched {owner}"
                    );
                });
                leases.Add(lease);
                Program.Require(
                    lease.Snapshot.Count == registrations
                        && lease.Snapshot.All(entry => entry.Owner == owner && entry.Effective),
                    $"{module.Id} installed {lease.Snapshot.Count} of {registrations} registrations"
                );
            }

            Program.Require(
                leases.All(lease => lease.IsActive),
                "all seven patch leases are active"
            );
            PatchStartupEntry[] entries = leases.SelectMany(lease => lease.Snapshot).ToArray();
            Program.Require(entries.Length == 196, $"196 registrations, got {entries.Length}");
            int transpilers = entries.Count(entry => entry.Kind == HarmonyPatchType.Transpiler);
            Program.Require(transpilers == 39, $"39 transpilers, got {transpilers}");
            int originals = entries.Select(entry => entry.Original).Distinct().Count();
            Program.Require(originals == 133, $"133 distinct originals, got {originals}");
            int pairs = entries.Select(entry => (entry.Owner, entry.Original)).Distinct().Count();
            Program.Require(pairs == 143, $"143 owner-method pairs, got {pairs}");
            foreach (
                Assembly assembly in entries
                    .Select(entry => entry.Original.Module.Assembly)
                    .Distinct()
            )
            {
                Program.VerifyPath(
                    assembly,
                    refs,
                    Path.Combine("Managed", assembly.GetName().Name + ".dll")
                );
            }

            VerifyCheckoutRewrites(modules[0].GetType());
            ScanOneCase.Run(PatchInstaller.GetOwner(Guid, "ProtonPerf"));
        }
    }

    private static void VerifyCheckoutRewrites(Type layout)
    {
        MethodInfo begin = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin));
        MethodInfo scan = AccessTools.DeclaredMethod(
            typeof(Register),
            "ScanOne",
            [typeof(CounterItem), typeof(bool)]
        );
        using var layoutSuspension = (IDisposable)
            AccessTools.DeclaredMethod(layout, "Suspend").Invoke(null, null);

        RequireRewrittenCalls(begin, "BeginThickness", "BeginDrop");
        RequireRewrittenCalls(
            scan,
            "StopAtScan",
            "GoAtScan",
            "ScanThickness",
            "AdvanceBagHeight",
            "TrackBagTarget",
            "ConfirmBagMotion"
        );
    }

    private static void RequireRewrittenCalls(MethodInfo original, params string[] required)
    {
        string[] calls = PatchProcessor
            .GetCurrentInstructions(original)
            .Select(instruction => (instruction.operand as MethodInfo)?.Name)
            .ToArray();
        foreach (string name in required)
        {
            Program.Require(
                calls.Count(call => call == name) == 1,
                $"composed shipping {original.Name} body calls {name} exactly once"
            );
        }
    }
}
