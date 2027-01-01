using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Patching;

public static class PatchInstaller
{
    private static readonly HashSet<string> Occupied = new(StringComparer.Ordinal);

    [SuppressMessage(
        "Globalization",
        "CA1308",
        Justification = "The SDK specifies lower-invariant Harmony owner IDs."
    )]
    public static string GetOwner(string pluginGuid, string moduleId)
    {
        if (string.IsNullOrWhiteSpace(pluginGuid))
        {
            throw new ArgumentException("A plugin GUID is required.", nameof(pluginGuid));
        }

        if (string.IsNullOrWhiteSpace(moduleId))
        {
            throw new ArgumentException("A module ID is required.", nameof(moduleId));
        }

        return (pluginGuid + "." + moduleId).ToLowerInvariant();
    }

    internal static void RequireAvailable(string owner)
    {
        if (
            string.IsNullOrEmpty(owner)
            || !owner.All(static c =>
                c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-'
            )
        )
        {
            throw new ArgumentException(
                "An exact lower-invariant owner is required.",
                nameof(owner)
            );
        }

        if (
            Occupied.Contains(owner)
            || Harmony
                .GetAllPatchedMethods()
                .Any(original =>
                    Harmony.GetPatchInfo(original).Owners.Contains(owner, StringComparer.Ordinal)
                )
        )
        {
            throw new InvalidOperationException($"Harmony owner '{owner}' is occupied.");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Any installation failure requires rollback."
    )]
    public static PatchLease Install(string owner, PatchPlan plan, Action<TeardownScope> activate)
    {
        RequireAvailable(owner);
        var harmony = new Harmony(owner);
        var lease = new PatchLease(harmony, plan, () => Occupied.Remove(owner));
        PatchPlan.PatchTarget[] targets = plan.Capture();
        lease.Preflight(targets);
        Occupied.Add(owner);
        try
        {
            lease.BindAdmission();
            foreach (PatchPlan.PatchTarget target in targets)
            {
                lease.Attempt(target);
            }

            lease.Verify();
            activate(lease.Scope);
            lease.Verify();
            lease.Publish();
            return lease;
        }
        catch (Exception primary)
        {
            try
            {
                lease.Dispose();
            }
            catch (PatchRollbackException rollback)
            {
                throw new PatchRollbackException(owner, [primary, rollback]);
            }

            throw;
        }
    }
}
