using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop.UI;
using Hshop.UI.Depth;
using Hshop.UI.ViewModels.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[SuppressMessage(
    "Usage",
    "CA2213",
    Justification = "The teardown scope owns the compiler and exact patch scope."
)]
internal sealed class FurnitureRefreshJourney : IDisposable
{
    private const string Foreign = "test.customitems.synthetic.furniture";
    private const string Native = "test.customitems.depth-native";
    private static FurnitureRefreshJourney? s_current;
    private readonly TeardownScope _scope = new();
    private readonly ManagedPatchCompilation _compilation = new(CustomItemsFixture.Refresh);
    private readonly ExactPatchScope _native = new(Native);
    private readonly DepthPcScreen _screen = (DepthPcScreen)
        RuntimeHelpers.GetUninitializedObject(typeof(DepthPcScreen));
    private int _bodies;
    private int _prefixes;
    private int _postfixes;
    private bool _veto;

    internal FurnitureRefreshJourney()
    {
        FurnitureRefreshJourney? previous = s_current;
        _scope.Register(() => s_current = previous);
        _scope.Register(_compilation.Dispose);
        _scope.Register(_native.Dispose);
        try
        {
            _native.Patch(
                CustomItemsFixture.Refresh,
                transpiler: Patch(nameof(NativeSeam), Priority.First)
            );
            s_current = this;
        }
        catch
        {
            _scope.Dispose();
            throw;
        }
    }

    internal IDisposable InstallForeign()
    {
        var scope = new ExactPatchScope(Foreign);
        try
        {
            scope.Patch(
                CustomItemsFixture.Refresh,
                prefix: Patch(nameof(Before)),
                postfix: Patch(nameof(After)),
                transpiler: Patch(nameof(Instrument))
            );
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    internal void RunRealProviderOrder(int order, CustomItemsFixture.Contract locked, Type provider)
    {
        using IDisposable? first = order is 0 or 1 ? InstallRealForeign(locked, provider) : null;
        using IDisposable? local = order == 0 ? null : CustomItemsFixture.InstallFurniture();
        using IDisposable? second = order == 2 ? InstallRealForeign(locked, provider) : null;
        VerifyRealForeignRefresh();
        VerifySignature(order != 0);
    }

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The teardown scope owns the patch before the provider hooks are installed."
    )]
    private TeardownScope InstallRealForeign(CustomItemsFixture.Contract locked, Type provider)
    {
        AccessTools
            .DeclaredField(typeof(HsScreen), "<Root>k__BackingField")
            .SetValue(_screen, VisualElementFixture.CreateDetachedVisualElement());
        var resources = new TeardownScope();
        try
        {
            SetProviderField(resources, provider, "section", "section");
            SetProviderField(resources, provider, "furnitureTab", "tab");
            var scope = new ExactPatchScope(locked.Guid);
            resources.Register(scope.Dispose);
            scope.Patch(
                CustomItemsFixture.Refresh,
                prefix: new HarmonyMethod(
                    CustomItemsFixture.CheckedCallback(
                        provider,
                        locked.Overlap.Prefix,
                        typeof(bool)
                    )
                ),
                postfix: new HarmonyMethod(
                    CustomItemsFixture.CheckedCallback(
                        provider,
                        locked.Overlap.Postfix,
                        typeof(void)
                    )
                )
            );
            return resources;
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    private static void SetProviderField(
        TeardownScope scope,
        Type provider,
        string field,
        string gameField
    )
    {
        FieldInfo target = AccessTools.DeclaredField(provider, field);
        object? previous = target.GetValue(null);
        scope.Register(() => target.SetValue(null, previous));
        target.SetValue(null, AccessTools.FieldRefAccess<DepthPcScreen, string>(gameField));
    }

    private void VerifyRealForeignRefresh()
    {
        _screen.section = "custom_goods";

        _compilation.GetWrapper<Action<DepthPcScreen, bool>>()(_screen, false);

        Assert.Equal("decor", _screen.section);
    }

    private void VerifySignature(bool local)
    {
        using var seam = new ExactPatchScope("tests.customitems.signature-surface");
        seam.Patch(
            CustomItemsFixture.Refresh,
            transpiler: new HarmonyMethod(
                typeof(RefreshSignatureSeam),
                nameof(RefreshSignatureSeam.KeepSignature)
            )
            {
                priority = Priority.Last,
            }
        );
        IDepthPcModel? previous = DepthHub.Pc;
        try
        {
            DepthHub.Pc = new RefreshSignatureSeam.Model();
            string oldSignature = new(RefreshSignatureSeam.Expected.AsSpan());
            _screen.lastKey = oldSignature;
            _screen.section = "custom_goods";

            _compilation.GetWrapper<Action<DepthPcScreen, bool>>()(_screen, false);

            Assert.Equal("decor", _screen.section);
            Assert.Equal(RefreshSignatureSeam.Expected, _screen.lastKey);
            Assert.Equal(local, ReferenceEquals(oldSignature, _screen.lastKey));
            VerifySignatureVeto();
        }
        finally
        {
            DepthHub.Pc = previous;
        }
    }

    private void VerifySignatureVeto()
    {
        using var veto = new ExactPatchScope("tests.customitems.signature-veto");
        veto.Patch(
            CustomItemsFixture.Refresh,
            prefix: Patch(nameof(VetoSignature), Priority.First)
        );
        string previous = new("signature before veto".AsSpan());
        _screen.lastKey = previous;

        _compilation.GetWrapper<Action<DepthPcScreen, bool>>()(_screen, false);

        Assert.Same(previous, _screen.lastKey);
    }

    private static bool VetoSignature() => false;

    internal void VerifyVetoAndSuccess()
    {
        Action<DepthPcScreen, bool> refresh = _compilation.GetWrapper<
            Action<DepthPcScreen, bool>
        >();
        var before = (_bodies, _prefixes, _postfixes);
        _veto = true;
        refresh(_screen, false);
        Assert.Equal(
            (before._bodies, before._prefixes + 1, before._postfixes + 1),
            (_bodies, _prefixes, _postfixes)
        );

        _veto = false;
        refresh(_screen, true);
        Assert.Equal(
            (before._bodies + 1, before._prefixes + 2, before._postfixes + 2),
            (_bodies, _prefixes, _postfixes)
        );
        Assert.Equal("foreign postprocessed", _screen.lastKey);
        Assert.Contains(
            Harmony.GetPatchInfo(CustomItemsFixture.Refresh).Transpilers,
            patch => patch.PatchMethod.DeclaringType == typeof(FurnitureSignaturePatch)
        );
    }

    internal void VerifyForeignSurvives()
    {
        Patches patchInfo = Harmony.GetPatchInfo(CustomItemsFixture.Refresh);
        Assert.Contains(Foreign, patchInfo.Owners);
        Assert.DoesNotContain(
            patchInfo.Transpilers,
            patch => patch.PatchMethod.DeclaringType == typeof(FurnitureSignaturePatch)
        );
        var before = (_bodies, _prefixes, _postfixes);
        _veto = false;

        _compilation.GetWrapper<Action<DepthPcScreen, bool>>()(_screen, true);

        Assert.Equal(
            (before._bodies + 1, before._prefixes + 1, before._postfixes + 1),
            (_bodies, _prefixes, _postfixes)
        );
    }

    private static bool Before(DepthPcScreen __instance)
    {
        FurnitureRefreshJourney current = s_current!;
        current._prefixes++;
        if (current._veto)
        {
            __instance.lastKey = "foreign switched tabs";
        }

        return !current._veto;
    }

    private static void After(DepthPcScreen __instance)
    {
        s_current!._postfixes++;
        if (!s_current._veto)
        {
            __instance.lastKey = "foreign postprocessed";
        }
    }

    private static IEnumerable<CodeInstruction> Instrument(IEnumerable<CodeInstruction> incoming) =>
        incoming.Prepend(
            new CodeInstruction(
                OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(FurnitureRefreshJourney), nameof(CountBody))
            )
        );

    private static void CountBody() => s_current!._bodies++;

    internal static IEnumerable<CodeInstruction> NativeSeam(IEnumerable<CodeInstruction> incoming)
    {
        MethodInfo frame = AccessTools.DeclaredPropertyGetter(
            typeof(Time),
            nameof(Time.frameCount)
        );
        foreach (CodeInstruction instruction in incoming)
        {
            if (instruction.Calls(frame))
            {
                instruction.opcode = OpCodes.Ldc_I4_0;
                instruction.operand = null;
            }

            yield return instruction;
        }
    }

    private static HarmonyMethod Patch(string name, int priority = Priority.Normal) =>
        new(typeof(FurnitureRefreshJourney), name) { priority = priority };

    public void Dispose() => _scope.Dispose();
}
