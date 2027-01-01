using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Verification;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

internal static class ModsBaseStartup
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The returned scope owns the isolation lease and host in reverse order."
    )]
    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Initialization and rollback failures both belong in the startup diagnostic."
    )]
    internal static IDisposable Start(ManualLogSource log)
    {
        var scope = new Resources.Scopes.TeardownScope();
        try
        {
            ModsBaseHost host = ModsBaseHost.Publish(log);
            scope.Register(host.Dispose);
            ProbeStartup.HostReady(host);
            log.LogInfo($"BASE_READY {ModsBasePlugin.Guid} {PluginVersion.Value}");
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
}
