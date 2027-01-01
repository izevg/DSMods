using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Verification;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

[BepInPlugin(Guid, "DojinshiShop ModsBase", PluginVersion.Value)]
public sealed class ModsBasePlugin : BaseUnityPlugin
{
    internal const string Guid = "com.dojinshishop.modsbase";
    private IDisposable? _host;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Guarded bootstrap must leave a loader-visible instance inert on failure."
    )]
    internal void Awake()
    {
        try
        {
            if (ProbeStartup.Arm(gameObject))
                _host = Bootstrap(Logger);
        }
        catch (Exception error)
        {
            ProbeStartup.FailStartup(error);
            Logger.LogError($"BASE_INIT_FAILED {Guid} {error}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IDisposable Bootstrap(ManualLogSource log)
    {
        AssemblyPreflight.VerifyPackage(
            typeof(ModsBasePlugin).Assembly,
            Paths.PluginPath,
            "DojinshiShop.ModsBase.Runtime",
            PluginVersion.Value,
            "DojinshiShop.ModsBase.Domain"
        );
        ProbeStartup.AdmitIsolation();
        return ModsBaseStartup.Start(log);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Unity teardown must surface failed rollback without losing the diagnostic."
    )]
    internal void OnDestroy()
    {
        IDisposable? host = _host;
        _host = null;
        try
        {
            try
            {
                ProbeStartup.HostStopping();
            }
            finally
            {
                host?.Dispose();
            }
        }
        catch (Exception error)
        {
            Logger.LogError($"BASE_STOP_FAILED {Guid} {error}");
        }
    }
}
