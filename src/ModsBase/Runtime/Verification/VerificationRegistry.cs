using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DojinshiShop.ModsBase.Runtime.Verification;

public interface IModVerificationSuite
{
    string ModGuid { get; }
    IReadOnlyList<VerificationCheck> Checks { get; }
    VerificationCatalog CaptureCatalog();
}

public sealed record VerificationCheck(string Id, Func<IEnumerator> Run);

public sealed record VerificationCatalog(
    IReadOnlyList<string> ModuleIds,
    IReadOnlyList<string> MethodSignatures,
    int OwnerMethodPairs,
    int Registrations,
    string RegistrationSha256,
    int FailedModules
);

internal sealed class VerificationRegistry
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private bool _sealed;

    internal void Register(IModVerificationSuite suite, ProbeProfile.Suite? selected = null)
    {
        RequireOpen();
        var entry = new Entry(suite, suite.Checks.ToArray());
        if (selected is not null)
            RequireChecks(entry, selected);
        if (
            string.IsNullOrWhiteSpace(suite.ModGuid)
            || entry.Checks.Any(check => string.IsNullOrWhiteSpace(check.Id) || check.Run is null)
            || entry.Checks.Select(check => check.Id).Distinct(StringComparer.Ordinal).Count()
                != entry.Checks.Length
            || !_entries.TryAdd(suite.ModGuid, entry)
        )
        {
            throw new InvalidOperationException("Invalid or duplicate verification registration.");
        }
    }

    internal Entry[] Seal(ProbeProfile.Suite[] expected)
    {
        RequireOpen();
        _sealed = true;
        if (expected.Length != _entries.Count)
            throw new InvalidOperationException("Verification suite set differs from the profile.");
        return expected.Select(Match).ToArray();
    }

    private Entry Match(ProbeProfile.Suite expected)
    {
        if (!_entries.TryGetValue(expected.modGuid, out Entry entry))
            throw new InvalidOperationException(
                $"Verification suite '{expected.modGuid}' is missing."
            );
        RequireChecks(entry, expected);
        return entry;
    }

    private static void RequireChecks(Entry entry, ProbeProfile.Suite expected)
    {
        if (
            !string.Equals(entry.Suite.ModGuid, expected.modGuid, StringComparison.Ordinal)
            || !entry
                .Checks.Select(check => check.Id)
                .SequenceEqual(expected.checkIds, StringComparer.Ordinal)
        )
        {
            throw new InvalidOperationException(
                $"Verification checks differ for '{expected.modGuid}'."
            );
        }
    }

    private void RequireOpen()
    {
        if (_sealed || Thread.CurrentThread != _owner)
            throw new InvalidOperationException(
                "Verification registration is closed or off the main thread."
            );
    }

    internal sealed record Entry(IModVerificationSuite Suite, VerificationCheck[] Checks);
}
