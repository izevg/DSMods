using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

internal sealed class ModuleRegistry : ISdkHost
{
    private readonly string _guid;
    private readonly ManualLogSource _log;
    private readonly Action _disconnect;
    private readonly Action _quarantine;
    private readonly SdkKernel _kernel;
    private readonly bool _ownsKernel;
    private readonly bool _trusted;
    private readonly Assembly? _trustedAssembly;
    private readonly ModContext _context;
    private readonly Stack<(string Id, PatchLease Lease)> _active = [];
    private bool _registered;
    private bool _closed;

    internal ModuleRegistry(string guid, ManualLogSource log, Action disconnect, Action quarantine)
        : this(
            guid,
            log,
            disconnect,
            quarantine,
            new SdkKernel(
                log,
                new Version(PluginVersion.Value),
                Path.Combine(Path.GetTempPath(), "dsmods_sdk_lod_" + Guid.NewGuid().ToString("N"))
            ),
            ownsKernel: true,
            trusted: true
        ) { }

    internal ModuleRegistry(
        string guid,
        ManualLogSource log,
        Action disconnect,
        Action quarantine,
        SdkKernel kernel,
        bool ownsKernel,
        bool trusted,
        Assembly? trustedAssembly = null
    )
    {
        _guid = guid;
        _log = log;
        _disconnect = disconnect;
        _quarantine = quarantine;
        _kernel = kernel;
        _ownsKernel = ownsKernel;
        _trusted = trusted;
        _trustedAssembly = trustedAssembly;
        _context = kernel.CreateContext(
            guid,
            moduleId: string.Empty,
            loadIndex: 0,
            trusted,
            ownerAssembly: trustedAssembly
        );
    }

    public IModContext Context => _context;

    public IReadOnlyList<PatchStartupEntry> PatchSnapshot { get; private set; } =
        FrozenListView<PatchStartupEntry>.Empty;

    public IReadOnlyList<string> ActiveModuleIds =>
        FrozenListView<string>.Wrap(_active.Reverse().Select(static module => module.Id).ToArray());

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
                $"Registration for '{_guid}' is closed or already used."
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
                    $"Registration rollback failed for '{_guid}'.",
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
            .Select(module => PatchInstaller.GetOwner(_guid, module.Id))
            .ToArray();
        if (owners.Distinct(StringComparer.Ordinal).Count() != owners.Length)
        {
            throw new InvalidOperationException($"Duplicate Harmony owner for '{_guid}'.");
        }

        foreach (string owner in owners)
        {
            PatchInstaller.RequireAvailable(owner);
        }

        _context.FreezeRegistries();
        var snapshot = new List<PatchStartupEntry>();
        for (int index = 0; index < ordered.Length && !_closed; index++)
        {
            Install(config, ordered[index], owners[index], snapshot);
        }

        if (!_closed)
        {
            _context.PublishRegistries();
        }

        PatchSnapshot = FrozenListView<PatchStartupEntry>.Wrap(snapshot.ToArray());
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
        _log.LogInfo($"MODULE_REGISTERED {_guid} {module.Id}");
        try
        {
            if (!TryPreparePlan(config, module, out plan) || plan is null)
            {
                return;
            }

            plan.RewriteDiagnostic = reason =>
                _log.LogError($"MODULE_REWRITE_INEFFECTIVE {_guid} {module.Id} {reason}");
            PatchLease? lease = InstallLease(module, owner, plan);
            if (lease is null)
            {
                return;
            }

            if (_closed)
            {
                lease.Dispose();
                return;
            }

            _active.Push((module.Id, lease));
            snapshot.AddRange(lease.Snapshot);
            _log.LogInfo($"MODULE_ACTIVE {_guid} {module.Id}");
        }
        catch (PatchRollbackException error)
        {
            _quarantine();
            _log.LogError($"MODULE_ROLLBACK_FAILED {_guid} {module.Id} {error}");
            throw;
        }
        catch (Exception error)
        {
            RecordModuleFailure(module.Id, owner, plan, snapshot, error);
        }
    }

    private bool TryPreparePlan(IModConfig config, IModModule module, out PatchPlan? plan)
    {
        plan = null;
        if (_closed)
        {
            return false;
        }

        bool enabled = config
            .Bind("Modules", module.Id, module.DefaultEnabled, module.Description)
            .Value;
        if (_closed)
        {
            return false;
        }

        module.Bind(config);
        if (_closed)
        {
            return false;
        }

        if (!enabled)
        {
            _log.LogInfo($"MODULE_DISABLED {_guid} {module.Id}");
            return false;
        }

        _log.LogInfo($"MODULE_INSTALLING {_guid} {module.Id}");
        plan = module.CreatePatchPlan();
        return !_closed;
    }

    private PatchLease? InstallLease(IModModule module, string owner, PatchPlan plan)
    {
        ModContext? moduleContext = null;
        bool abortedOnClose = false;
        Action<TeardownScope> activate = module is ISdkModule sdkModule
            ? scope =>
            {
                Assembly moduleAssembly = module.GetType().Assembly;
                bool moduleTrusted =
                    _trusted
                    && (
                        _trustedAssembly is null
                        || ReferenceEquals(moduleAssembly, _trustedAssembly)
                    );
                moduleContext = _kernel.CreateContext(
                    _guid,
                    module.Id,
                    loadIndex: 0,
                    moduleTrusted,
                    externalScope: scope,
                    ownerAssembly: moduleAssembly
                );
                scope.Register(moduleContext.Dispose);
                AbortIfClosed(ref abortedOnClose);
                sdkModule.Connect(moduleContext);
                AbortIfClosed(ref abortedOnClose);
                moduleContext.FreezeRegistries();
                module.Activate(scope);
                AbortIfClosed(ref abortedOnClose);
            }
            : scope =>
            {
                AbortIfClosed(ref abortedOnClose);
                module.Activate(scope);
                AbortIfClosed(ref abortedOnClose);
            };
        try
        {
            PatchLease lease = PatchInstaller.Install(owner, plan, activate);
            try
            {
                AbortIfClosed(ref abortedOnClose);
                moduleContext?.PublishRegistries();
                return lease;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
        catch (OperationCanceledException) when (abortedOnClose)
        {
            return null;
        }
    }

    private void AbortIfClosed(ref bool abortedOnClose)
    {
        if (_closed)
        {
            abortedOnClose = true;
            throw new OperationCanceledException();
        }
    }

    private void RecordModuleFailure(
        string moduleId,
        string owner,
        PatchPlan? plan,
        List<PatchStartupEntry> snapshot,
        Exception error
    )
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
        _log.LogError($"MODULE_FAILED {_guid} {moduleId} {error}");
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
            _log.LogInfo($"MODULE_STOPPING {_guid} {module.Id}");
            try
            {
                module.Lease.Dispose();
                _log.LogInfo($"MODULE_STOPPED {_guid} {module.Id}");
            }
            catch (Exception error)
            {
                _log.LogError($"MODULE_ROLLBACK_FAILED {_guid} {module.Id} {error}");
                errors.Add(error);
                _quarantine();
            }
        }

        DisposeOwnedSdk(errors);
        _disconnect();
        if (errors.Count != 0)
        {
            throw new AggregateException($"Teardown failed for '{_guid}'.", errors);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "SDK teardown errors are collected alongside lease rollback errors."
    )]
    private void DisposeOwnedSdk(List<Exception> errors)
    {
        try
        {
            _context.Dispose();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        if (_ownsKernel)
        {
            try
            {
                _kernel.Dispose();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }
    }
}
