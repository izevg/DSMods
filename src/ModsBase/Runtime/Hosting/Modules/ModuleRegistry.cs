using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Patching;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

internal sealed class ModuleRegistry(
    string guid,
    ManualLogSource log,
    Action disconnect,
    Action quarantine
) : IModHost
{
    private readonly Stack<(string Id, PatchLease Lease)> _active = [];
    private bool _registered;
    private bool _closed;

    public IReadOnlyList<PatchStartupEntry> PatchSnapshot { get; private set; } =
        Array.Empty<PatchStartupEntry>();

    public IReadOnlyList<string> ActiveModuleIds =>
        Array.AsReadOnly(_active.Reverse().Select(static module => module.Id).ToArray());

    public int FailedModuleCount { get; private set; }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Preserve the registration failure alongside any teardown failure."
    )]
    public void Register(IModConfig config, IReadOnlyList<IModModule> modules)
    {
        if (_closed || _registered)
        {
            throw new InvalidOperationException(
                $"Registration for '{guid}' is closed or already used."
            );
        }

        _registered = true;
        try
        {
            RegisterModules(config, modules);
        }
        catch (Exception error)
        {
            try
            {
                Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(
                    $"Registration rollback failed for '{guid}'.",
                    error,
                    cleanup
                );
            }

            throw;
        }
    }

    private void RegisterModules(IModConfig config, IReadOnlyList<IModModule> modules)
    {
        IModModule[] ordered = modules
            .OrderBy(static module => module.Id, StringComparer.Ordinal)
            .ToArray();
        string[] owners = ordered
            .Select(module => PatchInstaller.GetOwner(guid, module.Id))
            .ToArray();
        if (owners.Distinct(StringComparer.Ordinal).Count() != owners.Length)
        {
            throw new InvalidOperationException($"Duplicate Harmony owner for '{guid}'.");
        }

        foreach (string owner in owners)
        {
            PatchInstaller.RequireAvailable(owner);
        }

        var snapshot = new List<PatchStartupEntry>();
        for (int index = 0; index < ordered.Length; index++)
        {
            Install(config, ordered[index], owners[index], snapshot);
        }
        PatchSnapshot = Array.AsReadOnly(snapshot.ToArray());
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "An isolated module failure permits independent modules to activate."
    )]
    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The registry stack owns each installed lease until shutdown."
    )]
    private void Install(
        IModConfig config,
        IModModule module,
        string owner,
        List<PatchStartupEntry> snapshot
    )
    {
        PatchPlan? plan = null;
        log.LogInfo($"MODULE_REGISTERED {guid} {module.Id}");
        try
        {
            bool enabled = config
                .Bind("Modules", module.Id, module.DefaultEnabled, module.Description)
                .Value;
            module.Bind(config);
            if (!enabled)
            {
                log.LogInfo($"MODULE_DISABLED {guid} {module.Id}");
                return;
            }

            log.LogInfo($"MODULE_INSTALLING {guid} {module.Id}");
            plan = module.CreatePatchPlan();
            plan.RewriteDiagnostic = reason =>
                log.LogError($"MODULE_REWRITE_INEFFECTIVE {guid} {module.Id} {reason}");
            PatchLease lease = PatchInstaller.Install(owner, plan, module.Activate);
            _active.Push((module.Id, lease));
            snapshot.AddRange(lease.Snapshot);
            log.LogInfo($"MODULE_ACTIVE {guid} {module.Id}");
        }
        catch (PatchRollbackException error)
        {
            quarantine();
            log.LogError($"MODULE_ROLLBACK_FAILED {guid} {module.Id} {error}");
            throw;
        }
        catch (Exception error)
        {
            FailedModuleCount++;
            if (plan is not null)
            {
                snapshot.AddRange(
                    plan.Capture()
                        .SelectMany(target =>
                            target.Methods.Select(patch => new PatchStartupEntry(
                                owner,
                                target.Original,
                                patch.Kind,
                                Effective: false
                            ))
                        )
                );
            }
            log.LogError($"MODULE_FAILED {guid} {module.Id} {error}");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Cleanup failures are aggregated and quarantine the host."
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
        var errors = new List<Exception>();
        while (_active.TryPop(out var module))
        {
            log.LogInfo($"MODULE_STOPPING {guid} {module.Id}");
            try
            {
                module.Lease.Dispose();
                log.LogInfo($"MODULE_STOPPED {guid} {module.Id}");
            }
            catch (Exception error)
            {
                log.LogError($"MODULE_ROLLBACK_FAILED {guid} {module.Id} {error}");
                errors.Add(error);
                quarantine();
            }
        }
        disconnect();
        if (errors.Count != 0)
        {
            throw new AggregateException($"Teardown failed for '{guid}'.", errors);
        }
    }
}
