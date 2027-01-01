using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Patching;

public sealed class PatchLease : IDisposable
{
    private readonly Harmony _harmony;
    private readonly Action _releaseOwner;
    private readonly PatchPlan _plan;
    private readonly PatchAdmission _admission;
    private readonly Dictionary<MethodBase, PatchJournal> _journals = [];
    private readonly List<PatchJournal> _attempted = [];
    private bool _closed;

    internal PatchLease(Harmony harmony, PatchPlan plan, Action releaseOwner)
    {
        _harmony = harmony;
        _plan = plan;
        _admission = new PatchAdmission(plan.RewriteDiagnostic);
        _releaseOwner = releaseOwner;
    }

    internal TeardownScope Scope { get; } = new();

    public bool IsActive => _admission.IsOpen;

    internal void BindAdmission() => _plan.BindAdmission(_admission);

    public IReadOnlyList<PatchStartupEntry> Snapshot { get; private set; } =
        Array.Empty<PatchStartupEntry>();

    internal void Preflight(IEnumerable<PatchPlan.PatchTarget> targets)
    {
        foreach (PatchPlan.PatchTarget target in targets)
        {
            if (!_journals.TryGetValue(target.Original, out PatchJournal journal))
            {
                journal = new PatchJournal(target.Original, _harmony.Id);
                _journals.Add(target.Original, journal);
            }

            journal.Declare(target);
        }
    }

    internal void Attempt(PatchPlan.PatchTarget target)
    {
        PatchJournal journal = _journals[target.Original];
        if (journal.NoteAttempt(target))
        {
            _attempted.Add(journal);
        }

        target.Apply(_harmony);
    }

    internal void Verify()
    {
        VerifyOwnerCoverage(expectNoPatches: false);
        foreach (PatchJournal journal in _attempted)
        {
            journal.Verify();
        }
    }

    private void VerifyOwnerCoverage(bool expectNoPatches)
    {
        if (
            _harmony
                .GetPatchedMethods()
                .Any(original => expectNoPatches || !_journals.ContainsKey(original))
        )
        {
            throw new InvalidOperationException(
                $"Owner '{_harmony.Id}' has unexpected patched originals."
            );
        }
    }

    internal void Publish()
    {
        Snapshot = Array.AsReadOnly(
            _attempted.SelectMany(static journal => journal.StartupEntries()).ToArray()
        );
        _admission.Open();
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Cleanup attempts all original methods and preserves failures."
    )]
    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "Explicit shutdown aggregates cleanup failures for the caller to quarantine."
    )]
    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _admission.Close();
        var errors = new List<Exception>();
        try
        {
            Scope.Dispose();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        for (int index = _attempted.Count - 1; index >= 0; index--)
        {
            try
            {
                _attempted[index].Rollback(_harmony);
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        try
        {
            VerifyOwnerCoverage(expectNoPatches: true);
            if (errors.Count == 0)
            {
                _plan.BindAdmission(null);
            }
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        if (errors.Count != 0)
        {
            throw new PatchRollbackException(_harmony.Id, errors);
        }

        _releaseOwner();
    }
}

[SuppressMessage(
    "Design",
    "CA1032",
    Justification = "Rollback failures always carry an owner and underlying exceptions."
)]
public sealed class PatchRollbackException : AggregateException
{
    internal PatchRollbackException(string owner, IEnumerable<Exception> errors)
        : base($"MODULE_ROLLBACK_FAILED {owner}. Restart required.", errors) { }
}
