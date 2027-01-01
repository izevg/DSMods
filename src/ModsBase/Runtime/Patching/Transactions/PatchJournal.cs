using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PatchIdentity = DojinshiShop.ModsBase.Runtime.Patching.PatchInspector.PatchIdentity;

namespace DojinshiShop.ModsBase.Runtime.Patching;

internal sealed class PatchJournal(MethodBase original, string owner)
{
    private readonly PatchIdentity[] _prior = PatchInspector.Read(original);
    private readonly List<PatchIdentity> _declared = [];
    private readonly List<PatchIdentity> _attempted = [];

    internal void Declare(PatchPlan.PatchTarget target)
    {
        foreach (PatchIdentity patch in Describe(target))
        {
            if (_declared.Contains(patch) || _prior.Any(prior => prior.Method == patch.Method))
            {
                throw new InvalidOperationException(
                    $"Patch method '{patch.Method}' is already declared or shared on {original}."
                );
            }

            _declared.Add(patch);
        }
    }

    internal bool NoteAttempt(PatchPlan.PatchTarget target)
    {
        bool first = _attempted.Count == 0;
        _attempted.AddRange(Describe(target));
        return first;
    }

    internal void Verify()
    {
        PatchIdentity[] expected = [.. _prior, .. _attempted];
        RequireSame(PatchInspector.Read(original), expected);
    }

    internal IEnumerable<PatchStartupEntry> StartupEntries() =>
        _declared.Select(patch => new PatchStartupEntry(
            owner,
            original,
            patch.Kind,
            Effective: true
        ));

    internal void Rollback(Harmony harmony)
    {
        PatchIdentity[] current = PatchInspector.Read(original);
        var own = current.Where(patch => IsOwn(patch)).ToArray();
        var foreign = current.Where(patch => !IsOwn(patch)).ToArray();
        if (
            Except(own, _attempted).Count != 0
            || foreign.Any(patch => _attempted.Any(attempt => attempt.Method == patch.Method))
        )
        {
            throw new InvalidOperationException(
                $"Exclusive owner '{owner}' cannot be confirmed on {original}."
            );
        }

        harmony.Unpatch(original, HarmonyPatchType.All, owner);
        RequireSame(PatchInspector.Read(original), foreign);
    }

    private bool IsOwn(PatchIdentity patch) =>
        string.Equals(patch.Owner, owner, StringComparison.Ordinal);

    private IEnumerable<PatchIdentity> Describe(PatchPlan.PatchTarget target) =>
        target.Methods.Select(patch => new PatchIdentity(
            owner,
            patch.Kind,
            patch.Method.method,
            patch.Method.priority == -1 ? Priority.Normal : patch.Method.priority,
            PatchInspector.EncodeOrdering(patch.Method.before ?? []),
            PatchInspector.EncodeOrdering(patch.Method.after ?? [])
        ));

    private void RequireSame(PatchIdentity[] actual, PatchIdentity[] expected)
    {
        if (actual.Length != expected.Length || Except(actual, expected).Count != 0)
        {
            throw new InvalidOperationException(
                $"Unexpected patch multiset for '{owner}' on {original}."
            );
        }
    }

    private static List<PatchIdentity> Except(
        IEnumerable<PatchIdentity> entries,
        IEnumerable<PatchIdentity> expected
    )
    {
        var remaining = new List<PatchIdentity>(expected);
        return entries.Where(entry => !remaining.Remove(entry)).ToList();
    }
}
