using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BepInEx.Logging;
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
    private bool _stopped;
    private bool _quarantined;

    private ModsBaseHost(ManualLogSource log) => _log = log;

    internal static bool IsReady => s_current is { _stopped: false, _quarantined: false };

    internal static ModsBaseHost Publish(ManualLogSource log)
    {
        if (s_current is not null)
        {
            throw new InvalidOperationException("A ModsBase host is already published.");
        }

        return s_current = new ModsBaseHost(log);
    }

    public static bool TryConnect(
        string pluginGuid,
        string requiredMinSdk,
        string requiredMaxExclusiveSdk,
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

        var registration = new ModuleRegistry(
            pluginGuid,
            current._log,
            () => current._connections.Remove(pluginGuid),
            () => current._quarantined = true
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
