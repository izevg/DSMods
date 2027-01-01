using System;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal sealed class SuiteExecution(
    VerificationRegistry.Entry[] entries,
    ProbeProfile.Suite[] expected,
    string runId
) : IDisposable
{
    private readonly EnumeratorStack _frames = new();
    private ProtocolRecords.Result? _active;
    private int _passed;

    internal int FailedModules { get; private set; }

    internal ProtocolRecords.Suite[] Capture()
    {
        var catalogs = entries.Select(entry => entry.Suite.CaptureCatalog()).ToArray();
        FailedModules = catalogs.Sum(catalog => catalog.FailedModules);
        return catalogs.Zip(expected, ValidateCatalog).ToArray();
    }

    internal void Begin() => _frames.Start(Run);

    internal bool Step(Action guard) => _frames.Step(guard);

    internal void Fail()
    {
        if (_active is null)
            return;
        _active.status = "FAIL";
        _active.reasonCode = "CHECK_FAILED";
        _active.detail = "Verification check failed. See ModProbeDiag.";
        ProbeLog.Result(_active);
        ReportSummary(
            _active.modGuid,
            entries
                .Single(entry =>
                    string.Equals(entry.Suite.ModGuid, _active.modGuid, StringComparison.Ordinal)
                )
                .Checks.Length,
            failed: 1
        );
        _active = null;
    }

    [SuppressMessage("Design", "CA1065", Justification = "Preserve verification cleanup failures.")]
    public void Dispose() => _frames.Dispose();

    private IEnumerator Run()
    {
        foreach (var entry in entries)
        {
            _passed = 0;
            foreach (VerificationCheck check in entry.Checks)
            {
                _active = new ProtocolRecords.Result
                {
                    runId = runId,
                    modGuid = entry.Suite.ModGuid,
                    checkId = check.Id,
                    status = "PASS",
                };
                yield return check.Run();
                ProbeLog.Result(_active);
                _active = null;
                _passed++;
                yield return null;
            }

            ReportSummary(entry.Suite.ModGuid, entry.Checks.Length, failed: 0);
        }
    }

    private void ReportSummary(string guid, int count, int failed) =>
        ProbeLog.Summary(
            new ProtocolRecords.Summary
            {
                runId = runId,
                modGuid = guid,
                passed = _passed,
                failed = failed,
                expected = count,
            }
        );

    private static ProtocolRecords.Suite ValidateCatalog(
        VerificationCatalog actual,
        ProbeProfile.Suite pin
    )
    {
        if (
            actual.FailedModules != 0
            || actual.OwnerMethodPairs != pin.ownerMethodPairs
            || actual.Registrations != pin.registrations
            || !string.Equals(
                actual.RegistrationSha256,
                pin.registrationSha256,
                StringComparison.Ordinal
            )
            || actual.MethodSignatures.Count != pin.patchedMethods
            || !actual.ModuleIds.SequenceEqual(pin.moduleIds, StringComparer.Ordinal)
            || !actual.MethodSignatures.SequenceEqual(pin.methodSignatures, StringComparer.Ordinal)
        )
        {
            throw new InvalidOperationException(
                $"Effective patch catalog differs for '{pin.modGuid}'."
            );
        }
        return new ProtocolRecords.Suite
        {
            modGuid = pin.modGuid,
            moduleIds = actual.ModuleIds.ToArray(),
            methodSignatures = actual.MethodSignatures.ToArray(),
            patchedMethods = actual.MethodSignatures.Count,
            registrationSha256 = actual.RegistrationSha256,
        };
    }
}
