using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;

internal static class HostCases
{
    private static PatchAdmission s_admission;
    private const string Guid = "shipping.runner.mod";
    private static readonly Version SdkVersion = typeof(ModsBaseHost).Assembly.GetName().Version;
    private static readonly string MinSdk = SdkVersion.ToString(3);
    private static readonly string MaxSdk = VersionAfterSdk(1);
    private static readonly MethodInfo Target = AccessTools.DeclaredMethod(
        typeof(HostCases),
        nameof(Body)
    );

    internal static void Run(string name, string root)
    {
        using var log = new ManualLogSource(Guid);
        var config = new BepInExModConfig(
            new ConfigFile(System.IO.Path.Combine(root, "test.cfg"), saveOnInit: false)
            {
                SaveOnConfigSet = false,
            }
        );
        Program.Require(
            !ModsBaseHost.TryConnect(Guid, MinSdk, MaxSdk, out _, out _),
            "an unpublished Base refuses connections"
        );
        using ModsBaseHost host = Publish(log);
        if (string.Equals(name, "host-incompatible-sdk", StringComparison.Ordinal))
        {
            string upperBound = VersionAfterSdk(2);
            Program.Require(
                !ModsBaseHost.TryConnect(Guid, MaxSdk, upperBound, out _, out string reason)
                    && reason.Contains($"[{MaxSdk}, {upperBound})"),
                "incompatible SDK rejected"
            );
            return;
        }

        Program.Require(
            ModsBaseHost.TryConnect(Guid, MinSdk, MaxSdk, out IModHost mod, out _),
            "SDK connected"
        );
        using (mod)
        {
            switch (name)
            {
                case "host-base-first":
                    TeardownBaseFirst(host, mod, config);
                    return;
                case "host-failed-activation":
                    FailedActivation(mod, config);
                    return;
                case "host-duplicate-owner":
                    RefuseDuplicateOwners(mod, config);
                    return;
                case "host-owner-quarantine":
                    Quarantine(mod, config);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown host case");
            }
        }
    }

    private static string VersionAfterSdk(int patchIncrement) =>
        new Version(
            SdkVersion.Major,
            SdkVersion.Minor,
            SdkVersion.Build + patchIncrement
        ).ToString();

    private static ModsBaseHost Publish(ManualLogSource log) =>
        (ModsBaseHost)
            typeof(ModsBaseHost)
                .GetMethod("Publish", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, [log]);

    private static void TeardownBaseFirst(ModsBaseHost host, IModHost mod, IModConfig config)
    {
        int tornDown = 0;
        var module = new Module("First", scope => scope.Register(() => tornDown++));
        mod.Register(config, [module]);
        Program.Require(
            Body() == 17 && mod.PatchSnapshot.Count == 1,
            "registered patch actually executes"
        );
        host.Dispose();
        mod.Dispose();
        Program.Require(
            Body() == 7 && tornDown == 1,
            "Base-first teardown unpatches and releases once"
        );
        Program.Require(
            !ModsBaseHost.TryConnect(Guid, MinSdk, MaxSdk, out _, out _),
            "stopped Base admits no mod"
        );
    }

    private static void FailedActivation(IModHost mod, IModConfig config)
    {
        var cleanup = new List<int>();
        var bad = new Module(
            "A",
            scope =>
            {
                scope.Register(() => cleanup.Add(1));
                scope.Register(() => cleanup.Add(2));
                Program.Require(
                    Body() == 7 && Harmony.GetPatchInfo(Target).Owners.Count == 1,
                    "an effective but uncommitted patch preserves incoming behavior"
                );
                throw new InvalidOperationException("synthetic activation fault");
            }
        );
        var good = new Module("B", _ => { });
        mod.Register(config, [bad, good]);
        Program.Require(
            mod.FailedModuleCount == 1 && mod.PatchSnapshot.Count == 2,
            "clean failure leaves a degraded registration"
        );
        Program.Require(
            !mod.PatchSnapshot[0].Effective && mod.PatchSnapshot[1].Effective,
            "only the independent module became active"
        );
        Program.Require(
            cleanup.Count == 2 && cleanup[0] == 2 && cleanup[1] == 1,
            "activation cleanup ran in LIFO order"
        );
        Program.Require(Body() == 17, "failed activation's patch removed leaving only its sibling");
    }

    private static void RefuseDuplicateOwners(IModHost mod, IModConfig config)
    {
        var first = new Module("EXAMPLE", _ => { });
        var second = new Module("Example", _ => { });
        bool refused = false;
        try
        {
            mod.Register(config, [first, second]);
        }
        catch (InvalidOperationException error)
            when (error.Message.Contains("Duplicate Harmony owner"))
        {
            refused = true;
        }

        Program.Require(
            refused && Body() == 7,
            "lower-invariant duplicates are refused before installation"
        );
        Program.Require(
            first.BindCalls == 0 && second.BindCalls == 0,
            "duplicate owners are refused before binding"
        );
    }

    private static void Quarantine(IModHost mod, IModConfig config)
    {
        var bad = new Module(
            "A",
            scope =>
            {
                scope.Register(static () => throw new InvalidOperationException("cleanup fault"));
                throw new InvalidOperationException("activation fault");
            }
        );
        int laterActivations = 0;
        var notStarted = new Module("B", _ => laterActivations++);
        bool failed = false;
        try
        {
            mod.Register(config, [bad, notStarted]);
        }
        catch (AggregateException error) when (error.ToString().Contains("MODULE_ROLLBACK_FAILED"))
        {
            failed = true;
        }
        Program.Require(laterActivations == 0, "quarantine stops later module activation");
        Program.Require(failed, "cleanup failure is reported as MODULE_ROLLBACK_FAILED");
        Program.Require(Body() == 7, "cleanup fault still unpatches the module");
        Program.Require(
            !ModsBaseHost.TryConnect(notStarted.Id, MinSdk, MaxSdk, out _, out _),
            "quarantined Base admits no later mod"
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Body() => 7;

    private static void AddLocal(ref int __result)
    {
        if (s_admission?.IsOpen == true)
        {
            __result += 10;
        }
    }

    private sealed class Module(string id, Action<TeardownScope> activate) : IModModule
    {
        public string Id => id;

        public string Description => "Shipping runner patch fixture";

        public bool DefaultEnabled => true;

        internal int BindCalls { get; private set; }

        public void Bind(IModConfig config) => BindCalls++;

        public PatchPlan CreatePatchPlan()
        {
            var plan = new PatchPlan(admission => s_admission = admission);
            plan.Patch(Target, postfix: new HarmonyMethod(typeof(HostCases), nameof(AddLocal)));
            return plan;
        }

        public void Activate(TeardownScope scope) => activate(scope);
    }
}
