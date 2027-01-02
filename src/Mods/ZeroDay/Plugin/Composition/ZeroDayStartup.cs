using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.Runtime.Verification;
using DojinshiShop.ZeroDay.Verification;

namespace DojinshiShop.ZeroDay;

internal static class ZeroDayStartup
{
    internal static string MaxSdk { get; } = GetSdkUpperBound();

    private static string GetSdkUpperBound()
    {
        var minimum = new Version(PluginVersion.MinSdk);
        var upperBound =
            minimum.Major == 0
                ? new Version(0, minimum.Minor + 1, 0)
                : new Version(minimum.Major + 1, 0, 0);
        return upperBound.ToString();
    }

    internal static void Preflight()
    {
        if (
            !Chainloader.PluginInfos.TryGetValue(ZeroDayPlugin.BaseGuid, out PluginInfo selected)
            || selected.Instance == null
            || !string.Equals(
                selected.Metadata.GUID,
                ZeroDayPlugin.BaseGuid,
                StringComparison.Ordinal
            )
            || !ModsBaseHost.AcceptsVersion(selected.Metadata.Version, PluginVersion.MinSdk, MaxSdk)
            || !ModsBaseHost.IsReady
        )
        {
            throw new InvalidOperationException(
                $"'{ZeroDayPlugin.BaseGuid}' must be selected, live and Ready with SDK [{PluginVersion.MinSdk}, {MaxSdk})."
            );
        }

        var baseAssembly = typeof(ModsBasePlugin).Assembly;
        if (
            selected.Instance.GetType() != typeof(ModsBasePlugin)
            || !ReferenceEquals(selected.Instance.GetType().Assembly, baseAssembly)
            || !ReferenceEquals(typeof(IModHost).Assembly, baseAssembly)
        )
        {
            throw new InvalidOperationException(
                $"Conflicting '{ZeroDayPlugin.BaseGuid}' assembly binding."
            );
        }

        AssemblyPreflight.VerifySelected(baseAssembly, selected.Location);
        AssemblyPreflight.VerifyPackage(
            typeof(ZeroDayPlugin).Assembly,
            Paths.PluginPath,
            "DojinshiShop.ZeroDay",
            PluginVersion.Value,
            "DojinshiShop.ZeroDay.Domain"
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Rollback must preserve both the initialization and teardown failures."
    )]
    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The returned lifecycle scope owns the registration, and failed startup disposes that scope."
    )]
    internal static IDisposable Register(BaseUnityPlugin plugin, ManualLogSource log)
    {
        bool verifying = ProbeStartup.SelectProfile(
            typeof(ZeroDayPlugin).Assembly,
            "zero-day-release.json",
            ZeroDayPlugin.Guid
        );
        if (!TryConnectFromPlugin(plugin, out IModHost host, out string reason))
        {
            throw new InvalidOperationException(reason);
        }

        var scope = new TeardownScope();
        scope.Register(host.Dispose);
        try
        {
            var modules = ZeroDayModules.Create();
            if (verifying)
                ProbeStartup.Register(
                    new ZeroDayVerificationSuite(
                        host,
                        modules.Select(module => module.Id).ToArray()
                    )
                );
            host.Register(new BepInExModConfig(plugin.Config), modules);
            Publish(host, log, scope);
            return scope;
        }
        catch (Exception primary)
        {
            try
            {
                scope.Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryConnectFromPlugin(
        BaseUnityPlugin plugin,
        out IModHost host,
        out string reason
    ) =>
        ModsBaseHost.TryConnect(
            plugin,
            ZeroDayPlugin.Guid,
            PluginVersion.MinSdk,
            MaxSdk,
            out host,
            out reason
        );

    private static void Publish(IModHost host, ManualLogSource log, TeardownScope scope)
    {
        int patched = host
            .PatchSnapshot.Where(static patch => patch.Effective)
            .Select(static patch => patch.Original)
            .Distinct()
            .Count();
        ModuleHost.Log = log;
        ModuleHost.Publish(host.ActiveModuleIds, host.FailedModuleCount, patched);
        scope.Register(static () =>
        {
            ModuleHost.Log = null;
            ModuleHost.Publish([], 0, 0);
        });
        string status = host.FailedModuleCount == 0 ? "MOD_READY" : "MOD_DEGRADED";
        log.LogInfo(
            $"{status} {ZeroDayPlugin.Guid} active={host.ActiveModuleIds.Count} failed={host.FailedModuleCount} patched={patched}"
        );
    }
}
