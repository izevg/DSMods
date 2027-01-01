using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Patching;

public sealed class PatchPlan
{
    private readonly Action<PatchAdmission?>? _setAdmission;

    public PatchPlan(Action<PatchAdmission?>? setAdmission = null) => _setAdmission = setAdmission;

    internal void BindAdmission(PatchAdmission? admission) => _setAdmission?.Invoke(admission);

    private readonly List<PatchTarget> _targets = [];

    internal Action<string>? RewriteDiagnostic { get; set; }

    public void Prefix(MethodBase? original, Delegate patch) =>
        Patch(original, prefix: new HarmonyMethod(patch.Method));

    public void Postfix(MethodBase? original, Delegate patch) =>
        Patch(original, postfix: new HarmonyMethod(patch.Method));

    public void Transpile(MethodBase? original, Delegate patch) =>
        Patch(original, transpiler: new HarmonyMethod(patch.Method));

    public void Finalizer(MethodBase? original, Delegate patch) =>
        Patch(original, finalizer: new HarmonyMethod(patch.Method));

    public void Patch(
        MethodBase? original,
        HarmonyMethod? prefix = null,
        HarmonyMethod? postfix = null,
        HarmonyMethod? transpiler = null,
        HarmonyMethod? finalizer = null
    )
    {
        if (original is null || original.ContainsGenericParameters)
        {
            throw new InvalidOperationException(
                "The patch target must be a resolved, closed method."
            );
        }

        var target = new PatchTarget(original, prefix, postfix, transpiler, finalizer);
        if (
            !target.Methods.Any()
            || target.Methods.Any(static patch => patch.Method.method?.IsStatic != true)
        )
        {
            throw new InvalidOperationException(
                $"A resolved static patch is required for {original}."
            );
        }

        _targets.Add(target);
    }

    internal PatchTarget[] Capture() => _targets.ToArray();

    internal sealed record PatchTarget(
        MethodBase Original,
        HarmonyMethod? Prefix,
        HarmonyMethod? Postfix,
        HarmonyMethod? Transpiler,
        HarmonyMethod? Finalizer
    )
    {
        internal IEnumerable<(HarmonyPatchType Kind, HarmonyMethod Method)> Methods
        {
            get
            {
                if (Prefix is not null)
                    yield return (HarmonyPatchType.Prefix, Prefix);
                if (Postfix is not null)
                    yield return (HarmonyPatchType.Postfix, Postfix);
                if (Transpiler is not null)
                    yield return (HarmonyPatchType.Transpiler, Transpiler);
                if (Finalizer is not null)
                    yield return (HarmonyPatchType.Finalizer, Finalizer);
            }
        }

        internal void Apply(Harmony harmony) =>
            harmony.Patch(Original, Prefix, Postfix, Transpiler, Finalizer, ilmanipulator: null);
    }
}

public sealed record PatchStartupEntry(
    string Owner,
    MethodBase Original,
    HarmonyPatchType Kind,
    bool Effective
);

public sealed class PatchAdmission
{
    private readonly HashSet<object> _invalid = [];
    private readonly Action<string>? _diagnose;
    private bool _published;
    private bool _closed;

    internal PatchAdmission(Action<string>? diagnose) => _diagnose = diagnose;

    public bool IsOpen => _published && !_closed && _invalid.Count == 0;

    internal bool WasPublished => _published;

    internal void Open() => _published = true;

    internal void Close() => _closed = true;

    internal void ReportMismatch(object site, string reason)
    {
        if (_invalid.Add(site) && !_closed)
        {
            _diagnose?.Invoke(reason);
        }
    }

    internal void ReportMatch(object site) => _invalid.Remove(site);
}
