using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk;
using DojinshiShop.ModsBase.Runtime.Verification;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

public sealed class ModsBaseHost : IDisposable
{
    private static ModsBaseHost? s_current;
    private static readonly Version SdkVersion = new(PluginVersion.Value);
    private readonly Dictionary<string, ModuleRegistry> _connections = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ManualLogSource _log;
    private readonly SdkKernel _kernel;
    private readonly Func<string, Assembly?, BaseUnityPlugin?, Assembly?> _trustVerifier;
    private bool _stopped;
    private bool _quarantined;

    private ModsBaseHost(
        ManualLogSource log,
        string cacheDirectory,
        Func<string, Assembly?, BaseUnityPlugin?, Assembly?> trustVerifier
    )
    {
        _log = log;
        _trustVerifier = trustVerifier;
        _kernel = new SdkKernel(log, SdkVersion, cacheDirectory);
    }

    internal static bool IsReady => s_current is { _stopped: false, _quarantined: false };

    internal static ModsBaseHost Publish(ManualLogSource log) =>
        PublishForTest(log, DefaultCacheDirectory(), VerifyLiveTrustedPlugin);

    internal static ModsBaseHost PublishForTest(
        ManualLogSource log,
        string cacheDirectory,
        Func<string, Assembly?, BaseUnityPlugin?, Assembly?>? trustVerifier = null
    )
    {
        if (s_current is not null)
        {
            throw new InvalidOperationException("A ModsBase host is already published.");
        }

        return s_current = new ModsBaseHost(
            log,
            cacheDirectory,
            trustVerifier ?? VerifyLiveTrustedPlugin
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryConnect(
        string pluginGuid,
        string requiredMinSdk,
        string requiredMaxExclusiveSdk,
        out IModHost host,
        out string reason
    ) =>
        TryConnectCore(
            pluginGuid,
            requiredMinSdk,
            requiredMaxExclusiveSdk,
            Assembly.GetCallingAssembly(),
            plugin: null,
            out host,
            out reason
        );

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryConnect(
        BaseUnityPlugin plugin,
        string pluginGuid,
        string requiredMinSdk,
        string requiredMaxExclusiveSdk,
        out IModHost host,
        out string reason
    )
    {
        if (plugin is null)
        {
            host = null!;
            reason = "Connecting plugin instance is required.";
            return false;
        }

        return TryConnectCore(
            pluginGuid,
            requiredMinSdk,
            requiredMaxExclusiveSdk,
            Assembly.GetCallingAssembly(),
            plugin,
            out host,
            out reason
        );
    }

    private static bool TryConnectCore(
        string pluginGuid,
        string requiredMinSdk,
        string requiredMaxExclusiveSdk,
        Assembly? callerAssembly,
        BaseUnityPlugin? plugin,
        out IModHost host,
        out string reason
    )
    {
        host = null!;
        ModsBaseHost? current = s_current;
        if (!IsReady || current is null || !ProbeStartup.AllowsMod(pluginGuid))
        {
            reason = "ModsBase is not Ready.";
            return false;
        }

        if (!AcceptsVersion(SdkVersion, requiredMinSdk, requiredMaxExclusiveSdk))
        {
            reason =
                $"ModsBase SDK {SdkVersion} is outside [{requiredMinSdk}, {requiredMaxExclusiveSdk}).";
            return false;
        }

        if (string.IsNullOrWhiteSpace(pluginGuid) || current._connections.ContainsKey(pluginGuid))
        {
            reason = $"Invalid or already connected mod GUID '{pluginGuid}'.";
            return false;
        }

        Assembly? trustedAssembly = current._trustVerifier(pluginGuid, callerAssembly, plugin);
        var registration = new ModuleRegistry(
            pluginGuid,
            current._log,
            () => current._connections.Remove(pluginGuid),
            () => current._quarantined = true,
            current._kernel,
            ownsKernel: false,
            trusted: trustedAssembly is not null,
            trustedAssembly: trustedAssembly
        );
        current._connections.Add(pluginGuid, registration);
        host = registration;
        reason = string.Empty;
        return true;
    }

    internal static bool AcceptsVersion(Version sdk, string min, string max) =>
        Version.TryParse(min, out Version lower)
        && Version.TryParse(max, out Version upper)
        && sdk >= lower
        && sdk < upper;

    private static string DefaultCacheDirectory() =>
        string.IsNullOrWhiteSpace(Paths.CachePath)
            ? Path.Combine(Path.GetTempPath(), "dsmods_figure_lod")
            : Path.Combine(Paths.CachePath, "dsmods_figure_lod");

    internal static Assembly? VerifyLiveTrustedPlugin(
        string pluginGuid,
        Assembly? callingAssembly,
        BaseUnityPlugin? plugin = null
    )
    {
        if (string.IsNullOrWhiteSpace(Paths.BepInExConfigPath))
        {
            return null;
        }

        Dictionary<string, PluginInfo>? plugins = Chainloader.PluginInfos;
        if (plugins is null || !plugins.TryGetValue(pluginGuid, out PluginInfo? info))
        {
            return null;
        }

        return VerifyPluginInfo(info, pluginGuid, callingAssembly, plugin);
    }

    internal static Assembly? VerifyPluginInfo(
        PluginInfo? info,
        string pluginGuid,
        Assembly? callingAssembly,
        BaseUnityPlugin? plugin = null
    )
    {
        if (
            info is null
            || info.Metadata is null
            || callingAssembly is null
            || !string.Equals(info.Metadata.GUID, pluginGuid, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(info.Location)
            || !File.Exists(info.Location)
        )
        {
            return null;
        }

        if (
            plugin is not null
            && (
                IsDestroyedUnityObject(plugin)
                || !ReferenceEquals(callingAssembly, plugin.GetType().Assembly)
            )
        )
        {
            return null;
        }

        BaseUnityPlugin? loaded = info.Instance;
        if (!ReferenceEquals(loaded, null))
        {
            if (
                IsDestroyedUnityObject(loaded)
                || !ReferenceEquals(callingAssembly, loaded.GetType().Assembly)
            )
            {
                return null;
            }
        }

        try
        {
            AssemblyPreflight.VerifySelected(callingAssembly, info.Location);
        }
        catch (Exception error)
            when (error
                    is IOException
                        or FileLoadException
                        or BadImageFormatException
                        or UnauthorizedAccessException
            )
        {
            return null;
        }

        return callingAssembly;
    }

    private static bool IsDestroyedUnityObject(UnityEngine.Object target) => target == null;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Every dependent mod must be disposed even after a rollback failure."
    )]
    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "Explicit shutdown aggregates cleanup failures for the caller to quarantine."
    )]
    public void Dispose()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        var errors = new List<Exception>();
        foreach (ModuleRegistry registry in _connections.Values.Reverse().ToArray())
        {
            try
            {
                registry.Dispose();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        try
        {
            _kernel.Dispose();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        if (!_quarantined)
        {
            s_current = null;
        }

        if (errors.Count != 0)
        {
            throw new AggregateException("ModsBase teardown failed.", errors);
        }
    }
}
