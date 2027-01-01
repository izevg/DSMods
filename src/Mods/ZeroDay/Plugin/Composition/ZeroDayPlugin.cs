using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Verification;

namespace DojinshiShop.ZeroDay;

[BepInPlugin(Guid, "DojinshiShop ZeroDay", PluginVersion.Value)]
[BepInDependency(BaseGuid, PluginVersion.MinSdk)]
public sealed class ZeroDayPlugin : BaseUnityPlugin
{
    internal const string Guid = "com.dojinshishop.zeroday";
    internal const string BaseGuid = "com.dojinshishop.modsbase";
    private IDisposable? _registration;

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Failures at the typed bootstrap boundary leave ZeroDay inert."
    )]
    internal void Awake()
    {
        try
        {
            _registration = Bootstrap(this, Logger);
        }
        catch (Exception error)
        {
            ProbeStartup.FailStartup(error);
            Logger.LogError($"MOD_INIT_FAILED {Guid} {error}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IDisposable Bootstrap(BaseUnityPlugin plugin, ManualLogSource log)
    {
        ZeroDayStartup.Preflight();
        return ZeroDayStartup.Register(plugin, log);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Unity teardown must surface failed rollback without losing the diagnostic."
    )]
    internal void OnDestroy()
    {
        IDisposable? registration = _registration;
        _registration = null;
        try
        {
            registration?.Dispose();
        }
        catch (Exception error)
        {
            Logger.LogError($"MOD_STOP_FAILED {Guid} {error}");
        }
    }
}
