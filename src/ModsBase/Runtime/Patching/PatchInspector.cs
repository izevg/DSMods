using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Patching;

public static class PatchInspector
{
    public static bool HasForeignPatches(MethodBase target, string ownOwnerPrefix)
    {
        if (string.IsNullOrWhiteSpace(ownOwnerPrefix))
        {
            throw new ArgumentException("An owner prefix is required.", nameof(ownOwnerPrefix));
        }

        string prefix = ownOwnerPrefix.EndsWith('.') ? ownOwnerPrefix : ownOwnerPrefix + ".";
        return Read(target)
            .Any(patch =>
                !string.Equals(patch.Owner, ownOwnerPrefix, StringComparison.Ordinal)
                && !patch.Owner.StartsWith(prefix, StringComparison.Ordinal)
            );
    }

    internal static PatchIdentity[] Read(MethodBase original)
    {
        Patches? info = Harmony.GetPatchInfo(original);
        if (info is null)
        {
            return [];
        }

        return
        [
            .. Read(info.Prefixes, HarmonyPatchType.Prefix),
            .. Read(info.Postfixes, HarmonyPatchType.Postfix),
            .. Read(info.Transpilers, HarmonyPatchType.Transpiler),
            .. Read(info.Finalizers, HarmonyPatchType.Finalizer),
            .. Read(info.ILManipulators, HarmonyPatchType.ILManipulator),
        ];
    }

    private static IEnumerable<PatchIdentity> Read(
        IEnumerable<Patch> patches,
        HarmonyPatchType kind
    ) =>
        patches.Select(patch => new PatchIdentity(
            patch.owner,
            kind,
            patch.PatchMethod,
            patch.priority,
            EncodeOrdering(patch.before),
            EncodeOrdering(patch.after)
        ));

    internal static string EncodeOrdering(IEnumerable<string> ownerIds) =>
        string.Concat(
            ownerIds.Select(static owner =>
                owner is null
                    ? "-"
                    : $"{owner.Length.ToString(CultureInfo.InvariantCulture)}:{owner}"
            )
        );

    internal sealed record PatchIdentity(
        string Owner,
        HarmonyPatchType Kind,
        MethodInfo Method,
        int Priority,
        string Before,
        string After
    );
}
