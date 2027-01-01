using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Isolation;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Verification;

public static class ProbeStartup
{
    private static ProbeSession? s_session;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Reject all preflight failures before dependent Awake."
    )]
    internal static bool Arm(GameObject root)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (!ProbeArguments.IsRequested(args))
            return true;

        var probe = root.AddComponent<ProbeSession>();
        s_session = probe;
        try
        {
            probe.Configure(ProbeArguments.Parse(args));
            if (string.Equals(probe.Arguments.Mode, "boot", StringComparison.Ordinal))
                probe.SelectProfile(typeof(ModsBasePlugin).Assembly, "modsbase-boot.json");
            return true;
        }
        catch (Exception error)
        {
            probe.Reject(error);
            return false;
        }
    }

    internal static void AdmitIsolation()
    {
        if (s_session is not { } session)
            return;
        var isolation = SaveDirectoryIsolation.Acquire(
            session.Arguments.SaveDir,
            Application.persistentDataPath
        );
        session.Isolation = isolation;
        isolation.ProtectShippingWrites();
    }

    public static bool SelectProfile(Assembly owner, string resource, string pluginGuid)
    {
        if (s_session is not { } session)
            return false;

        session.SelectProfile(owner, resource);
        if (!AllowsMod(pluginGuid))
            throw new InvalidOperationException(
                $"The probe profile does not select '{pluginGuid}'."
            );
        return true;
    }

    internal static bool AllowsMod(string pluginGuid) =>
        s_session is null
        || (
            s_session is { IsRejected: false, Profile: { } profile }
            && profile.suites.Any(suite =>
                string.Equals(suite.modGuid, pluginGuid, StringComparison.Ordinal)
            )
        );

    public static void Register(IModVerificationSuite suite)
    {
        if (s_session is not { } session || !AllowsMod(suite.ModGuid))
            throw new InvalidOperationException("No matching verification session is armed.");
        var selected = session.Profile!.suites.Single(pin =>
            string.Equals(pin.modGuid, suite.ModGuid, StringComparison.Ordinal)
        );
        session.Registry.Register(suite, selected);
    }

    internal static void HostReady(ModsBaseHost host)
    {
        if (s_session is { } session)
            session.Teardown = host.Dispose;
    }

    internal static void HostStopping()
    {
        if (s_session is { } session)
            session.CheckBeforeHostStop();
    }

    internal static void FailStartup(Exception error)
    {
        if (s_session is { } session)
            session.Reject(error);
    }
}
