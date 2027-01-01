using System;
using System.Collections.Generic;
using BepInEx.Logging;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

// Adapter for the existing verification probe until the verification protocol cutover.
internal static class ModuleHost
{
    internal static ManualLogSource? Log { get; set; }

    internal static IReadOnlyList<string> ActiveModuleIds { get; private set; } =
        Array.Empty<string>();

    internal static int FailedModuleCount { get; private set; }

    internal static int PatchedMethodCount { get; private set; }

    internal static void Publish(IReadOnlyList<string> ids, int failed, int patched)
    {
        ActiveModuleIds = ids;
        FailedModuleCount = failed;
        PatchedMethodCount = patched;
    }
}
