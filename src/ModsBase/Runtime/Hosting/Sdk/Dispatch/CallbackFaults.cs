using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using BepInEx.Logging;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Dispatch;

internal static class CallbackFaults
{
    internal static bool IsFatal(Exception error) =>
        error
            is OutOfMemoryException
                or StackOverflowException
                or ThreadAbortException
                or AccessViolationException;

    internal static void Report(
        ManualLogSource? log,
        string owner,
        string channel,
        string phase,
        Exception error
    ) => log?.LogError($"SDK_CALLBACK_FAULT owner={owner} channel={channel} phase={phase} {error}");

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Fault boundary isolates non-fatal listener exceptions while rethrowing fatal CLR errors."
    )]
    internal static bool TryInvoke(
        ManualLogSource? log,
        string owner,
        string channel,
        string phase,
        Action action
    )
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error) when (!IsFatal(error))
        {
            Report(log, owner, channel, phase, error);
            return false;
        }
    }
}
