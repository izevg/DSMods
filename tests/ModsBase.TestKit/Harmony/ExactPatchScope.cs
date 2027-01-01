using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using HarmonyLib;

namespace DojinshiShop.ModsBase.TestKit.Harmony;

internal sealed class ExactPatchScope(string owner) : IDisposable
{
    [SuppressMessage(
        "Usage",
        "CA2213",
        Justification = "The fixture only removes its exact owner on each attempted original."
    )]
    private readonly HarmonyLib.Harmony _harmony = new(owner);
    private readonly HashSet<MethodBase> _attempted = [];
    private bool _closed;

    internal void Patch(
        MethodBase original,
        HarmonyMethod? postfix = null,
        HarmonyMethod? transpiler = null,
        HarmonyMethod? prefix = null
    )
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        _attempted.Add(original);
        _harmony.Patch(
            original,
            prefix: prefix,
            postfix: postfix,
            transpiler: transpiler,
            ilmanipulator: null
        );
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        foreach (MethodBase original in _attempted)
        {
            _harmony.Unpatch(original, HarmonyPatchType.All, owner);
        }
    }
}
