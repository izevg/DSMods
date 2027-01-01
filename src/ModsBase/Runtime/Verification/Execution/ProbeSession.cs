using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Isolation;
using DojinshiShop.ModsBase.Runtime.Verification.World;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Verification;

[SuppressMessage(
    "Design",
    "CA1001",
    Justification = "Unity OnDisable owns runner cleanup, while save bindings stay isolated until process exit."
)]
[SuppressMessage(
    "Design",
    "CA1031",
    Justification = "Unity callbacks must reject all verification and cleanup failures."
)]
internal sealed class ProbeSession : MonoBehaviour
{
    private readonly ProbeShop _shop = new();
    private ProbeArguments? _args;
    private SuiteExecution? _run;
    private float _armedAt;
    private int _exceptions;
    private Exception? _rejection;
    private bool _started;
    private bool _running;
    private bool _finished;

    internal ProbeArguments Arguments =>
        _args ?? throw new InvalidOperationException("No probe arguments.");
    internal ProbeProfile? Profile { get; private set; }
    internal bool IsRejected => _rejection is not null;
    internal VerificationRegistry Registry { get; } = new();
    internal SaveDirectoryIsolation? Isolation { get; set; }
    internal Action? Teardown { get; set; }

    internal void OnEnable()
    {
        _armedAt = Time.realtimeSinceStartup;
        Application.logMessageReceived += RecordUnityError;
    }

    internal void Configure(ProbeArguments args) => _args = args;

    internal void SelectProfile(Assembly owner, string resource) =>
        Profile ??= ProbeProfile.Load(Arguments, owner, resource);

    internal void Reject(Exception error)
    {
        _rejection ??= error;
        ProbeLog.Diagnostic(error);
    }

    internal void Update()
    {
        if (_finished)
            return;
        try
        {
            if (_rejection is not null)
            {
                Finish("REJECTED", "PREFLIGHT_REJECTED", []);
                return;
            }
            Guard();
            Step();
        }
        catch (Exception error)
        {
            ProbeLog.Diagnostic(error);
            Abort();
        }
    }

    private void Step()
    {
        if (!_started)
            StartVerification();
        if (_running)
        {
            if (!_run!.Step(Guard))
                FinishOk();
        }
        else if (_shop.Tick(string.Equals(Arguments.Mode, "verify", StringComparison.Ordinal)))
        {
            _run!.Begin();
            _running = true;
        }
    }

    private void StartVerification()
    {
        var profile = Profile ?? throw new InvalidOperationException("No selected probe profile.");
        var entries = Registry.Seal(profile.suites);
        _run = new SuiteExecution(entries, profile.suites, Arguments.RunId);
        _run.Capture();
        ProbeLog.Start(
            new ProtocolRecords.Start
            {
                runId = Arguments.RunId,
                mode = Arguments.Mode,
                profileId = Arguments.ProfileId,
                profileSha256 = Arguments.ProfileSha256,
                sandboxAccepted = true,
            }
        );
        _started = true;
    }

    private void FinishOk()
    {
        Guard();
        var suites = _run!.Capture();
        _run.Dispose();
        Teardown?.Invoke();
        Guard();
        Finish("OK", "", suites);
    }

    private void Abort()
    {
        try
        {
            _run?.Dispose();
        }
        catch (Exception error)
        {
            ProbeLog.Diagnostic(error);
        }
        _run?.Fail();
        Finish(
            _started ? "ABORTED" : "REJECTED",
            _started ? "RUN_FAILED" : "PREFLIGHT_REJECTED",
            []
        );
    }

    private void Finish(string status, string reason, ProtocolRecords.Suite[] suites)
    {
        _finished = true;
        ProbeLog.Complete(
            new ProtocolRecords.Complete
            {
                runId = _args?.RunId ?? "",
                mode = _args?.Mode ?? "",
                profileId = _args?.ProfileId ?? "",
                profileSha256 = _args?.ProfileSha256 ?? "",
                status = status,
                reasonCode = reason,
                detail = reason.Length == 0 ? "" : "See ModProbeDiag.",
                failedModules = _run?.FailedModules ?? 0,
                exceptions = _exceptions,
                suites = suites,
            }
        );
        ProbeLog.Flush();
        Application.Quit(string.Equals(status, "OK", StringComparison.Ordinal) ? 0 : 1);
    }

    private void Guard()
    {
        if (
            Time.realtimeSinceStartup - _armedAt
            > (string.Equals(Arguments.Mode, "boot", StringComparison.Ordinal) ? 120 : 260)
        )
            throw new TimeoutException("Probe deadline exceeded.");
        if (_exceptions != 0)
            throw new InvalidOperationException("Unity emitted a runtime error.");
        (Isolation ?? throw new InvalidOperationException("No isolation lease.")).Validate();
    }

    private void RecordUnityError(string condition, string stackTrace, LogType type)
    {
        if (type is LogType.Exception or LogType.Error or LogType.Assert)
            _exceptions++;
    }

    internal void CheckBeforeHostStop()
    {
        if (_finished)
            return;
        try
        {
            _run?.Dispose();
            if (_started)
                _run?.Capture();
        }
        finally
        {
            if (_args is not null)
                Finish("ABORTED", "HOST_STOPPED", []);
        }
    }

    internal void OnDisable()
    {
        Application.logMessageReceived -= RecordUnityError;
        try
        {
            CheckBeforeHostStop();
        }
        catch (Exception error)
        {
            ProbeLog.Diagnostic(error);
            if (!_finished)
                Abort();
        }
    }
}
