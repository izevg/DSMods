using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

public sealed class CounterGoodsLayoutModule : IModModule, ISdkModule
{
    private static int s_suspended;
    private static PatchAdmission? s_admission;

    [ThreadStatic]
    private static ScanTransition? s_scan;

    private static readonly MethodInfo NativeBegin = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.Begin),
        [typeof(CustomerAgent), typeof(List<Product>)]
    );
    private static readonly MethodInfo NativeStop = AccessTools.DeclaredMethod(
        typeof(CounterMove),
        nameof(CounterMove.Stop)
    );
    private static readonly MethodInfo NativeGo = AccessTools.DeclaredMethod(
        typeof(CounterMove),
        nameof(CounterMove.Go)
    );
    private static readonly MethodInfo NativeScan = AccessTools.DeclaredMethod(
        typeof(Register),
        nameof(Register.ScanOne)
    );

    private const string PatchOwner = "com.dojinshishop.zeroday.countergoodslayout";
    internal const string ScanFromTheFrontOwner = "hj.doujinshopsimulator.scanfromthefront";

    internal static bool HasForeignMoveHooks() =>
        HasForeignHooks(NativeStop) || HasForeignHooks(NativeGo);

    // ScanFromTheFront installs Harmony postfixes on Register.Begin and Register.ScanOne even when
    // disabled in its config. Yield per-session pose ownership whenever its owner holds a live
    // patch on either method, unless its public BepInEx General/Enabled entry explicitly reports
    // false. CounterTapestry and VisualRendering patches on Register never trigger a yield.
    internal static bool ShouldYieldCheckoutPoseOwnership() =>
        (
            HasPatchOwner(NativeBegin, ScanFromTheFrontOwner)
            || HasPatchOwner(NativeScan, ScanFromTheFrontOwner)
        ) && !IsScanFromTheFrontExplicitlyDisabled();

    internal static bool IsConfigDisabled(ConfigFile? config) =>
        config is not null
        && config.TryGetEntry("General", "Enabled", out ConfigEntry<bool> enabled)
        && !enabled.Value;

    private static bool IsScanFromTheFrontExplicitlyDisabled()
    {
        if (
            string.IsNullOrWhiteSpace(Paths.BepInExConfigPath)
            || Chainloader.PluginInfos is null
            || !Chainloader.PluginInfos.TryGetValue(ScanFromTheFrontOwner, out PluginInfo? info)
            || info?.Instance is not BaseUnityPlugin plugin
        )
        {
            return false;
        }

        return IsConfigDisabled(plugin.Config);
    }

    private static bool HasPatchOwner(MethodInfo? target, string owner) =>
        target is not null
        && Harmony
            .GetPatchInfo(target)
            ?.Owners.Any(existing => string.Equals(existing, owner, StringComparison.Ordinal))
            == true;

    private static bool HasForeignHooks(MethodInfo target) =>
        Harmony
            .GetPatchInfo(target)
            ?.Owners.Any(owner => !string.Equals(owner, PatchOwner, StringComparison.Ordinal))
        == true;

    private static bool CanPatch => s_suspended == 0 && s_admission?.IsOpen != false;

    public string Id => "CounterGoodsLayout";

    public string Description => "Arrange checkout goods in separate counter and bagging zones.";

    public bool DefaultEnabled => true;

    public void Bind(IModConfig config)
    {
        RegisterCounterWidth.Enabled = config.Bind(
            Id,
            "WidenRegisterCounter",
            true,
            new BepInEx.Configuration.ConfigDescription(
                "Widen the checkout tabletop and move the POS and scanner to the side."
            )
        );
    }

    public PatchPlan CreatePatchPlan()
    {
        var plan = new PatchPlan(static admission => s_admission = admission);
        foreach (var (target, prefix, postfix) in CheckoutPatches())
        {
            bool scan = string.Equals(
                target.Name,
                nameof(Register.ScanOne),
                StringComparison.Ordinal
            );
            plan.Patch(
                target,
                prefix is null ? null : new HarmonyMethod(prefix),
                scan ? null : new HarmonyMethod(postfix),
                transpiler: scan
                    ? new HarmonyMethod(typeof(CounterGoodsLayoutModule), nameof(ScanHandoff))
                    : null,
                finalizer: scan ? new HarmonyMethod(postfix) : null
            );
        }

        plan.Postfix(
            AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go)),
            CounterMovePatches.AfterGo
        );
        plan.Prefix(
            AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Update)),
            CounterMovePatches.BeforeMoveUpdate
        );
        MethodInfo apply = AccessTools.DeclaredMethod(
            typeof(RegisterLayout),
            nameof(RegisterLayout.Apply)
        );
        plan.Prefix(apply, RegisterCounterWidth.BeforeApply);
        plan.Postfix(apply, RegisterCounterWidth.AfterApply);
        plan.Postfix(
            AccessTools.DeclaredMethod(typeof(RegisterMode), nameof(RegisterMode.TargetPose)),
            (RegisterCounterWidth.CameraPostfix)RegisterCounterWidth.AfterCamera
        );
        return plan;
    }

    public void Connect(IModContext context) => CounterClaim.Connect(context);

    public void Activate(TeardownScope scope)
    {
        scope.Register(RegisterCounterWidth.RestoreAll);
        SceneManager.sceneUnloaded += RegisterCounterWidth.OnSceneUnloaded;
        scope.Register(static () =>
            SceneManager.sceneUnloaded -= RegisterCounterWidth.OnSceneUnloaded
        );
        SceneManager.sceneUnloaded += CounterSceneReader.OnSceneUnloaded;
        scope.Register(static () =>
            SceneManager.sceneUnloaded -= CounterSceneReader.OnSceneUnloaded
        );
        scope.Register(CounterSceneReader.ClearCache);
        scope.Register(CounterProductGeometry.ClearCache);
        scope.Register(RegisterGoods.Drain);
    }

    internal static IDisposable Suspend()
    {
        var scope = new TeardownScope();
        s_suspended++;
        scope.Register(static () => s_suspended--);
        return scope;
    }

    internal static (
        MethodInfo Target,
        MethodInfo? Prefix,
        MethodInfo Postfix
    )[] CheckoutPatches() =>
        [
            Resolve(
                nameof(Register.Begin),
                [typeof(CustomerAgent), typeof(List<Product>)],
                nameof(BeforeBegin),
                nameof(AfterBegin)
            ),
            Resolve(
                nameof(Register.ScanOne),
                [typeof(CounterItem), typeof(bool)],
                nameof(BeforeScan),
                nameof(AfterScan)
            ),
            Resolve(
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)],
                nameof(BeforeClear),
                nameof(AfterClear)
            ),
        ];

    private static (MethodInfo Target, MethodInfo? Prefix, MethodInfo Postfix) Resolve(
        string method,
        Type[] arguments,
        string? prefix,
        string postfix
    ) =>
        (
            AccessTools.DeclaredMethod(typeof(Register), method, arguments)
                ?? throw new MissingMethodException(typeof(Register).FullName, method),
            prefix is not null
                ? AccessTools.DeclaredMethod(typeof(CounterGoodsLayoutModule), prefix)
                    ?? throw new MissingMethodException(
                        typeof(CounterGoodsLayoutModule).FullName,
                        prefix
                    )
                : null,
            AccessTools.DeclaredMethod(typeof(CounterGoodsLayoutModule), postfix)
                ?? throw new MissingMethodException(
                    typeof(CounterGoodsLayoutModule).FullName,
                    postfix
                )
        );

    private sealed record BeginTransition(
        CheckoutSession? Session,
        Product[]? Basket,
        bool YieldPoseOwnership
    );

    private sealed class ScanTransition(
        Register register,
        CheckoutSession session,
        CheckoutLine line,
        CounterItem item
    )
    {
        internal ScanTransition? Previous { get; } = s_scan;
        internal Register Register { get; } = register;
        internal CheckoutSession Session { get; } = session;
        internal CheckoutLine Line { get; } = line;
        internal int Index { get; } = item.line;
        internal CounterItem Item { get; } = item;
        internal Product Product { get; } = item.product;
        internal CounterMoveAdapter.MotionIdentity Motion { get; set; } =
            CounterMoveAdapter.CaptureMotion(item);
        internal bool ForeignMotion { get; set; }
        internal RegisterGoods.ScanValidation? Validation { get; set; }
        internal NativeBagMove? DeferredGo { get; set; }
    }

    private static void BeforeBegin(
        Register __instance,
        List<Product>? basket,
        out BeginTransition? __state
    )
    {
        if (
            CanPatch
            && RegisterCounterWidth.HasWidenedUnits
            && __instance != null
            && __instance.mat != null
        )
        {
            RegisterCounterWidth.EnsureBagStandShifted(__instance.mat.transform.parent);
        }

        __state = CanPatch
            ? new(__instance!.Session, basket?.ToArray(), ShouldYieldCheckoutPoseOwnership())
            : null;
    }

    private static void AfterBegin(
        Register __instance,
        bool __runOriginal,
        bool __result,
        BeginTransition? __state
    )
    {
        if (
            CanPatch
            && __runOriginal
            && __result
            && __state?.Basket is { } basket
            && !ReferenceEquals(__instance.Session, __state.Session)
        )
        {
            if (__state.YieldPoseOwnership || ShouldYieldCheckoutPoseOwnership())
            {
                RegisterGoods.Clear(__instance);
                return;
            }

            if (__instance.items.Count == basket.Length && BasketMatches(__instance, basket))
            {
                RegisterGoods.Begin(__instance);
            }
        }
    }

    private static bool BasketMatches(Register register, Product[] basket)
    {
        foreach (CounterItem item in register.items)
        {
            if (
                item == null
                || (uint)item.line >= (uint)basket.Length
                || !ReferenceEquals(item.product, basket[item.line])
            )
            {
                return false;
            }
        }

        return true;
    }

    private sealed record NativeBagMove(
        GameObject Object,
        Vector3 Position,
        Quaternion Rotation,
        float Time,
        float Delay,
        float Lift
    );

    internal static RegisterGoods.ScanValidation? ValidationFor(Register register, CounterItem item)
    {
        if (
            s_scan is not { } scan
            || !ReferenceEquals(scan.Register, register)
            || !ReferenceEquals(scan.Item, item)
            || !scan.Line.scanned
            || scan.ForeignMotion
            || !ReferenceEquals(scan.Session, register.Session)
        )
        {
            return null;
        }

        return scan.Validation ??= new RegisterGoods.ScanValidation();
    }

    internal static void InvalidateScanValidation()
    {
        if (s_scan is { } scan)
        {
            scan.Validation = null;
        }
    }

    private static void BeforeScan(
        Register __instance,
        CounterItem? it,
        out ScanTransition? __state
    )
    {
        InvalidateScanValidation();
        CheckoutSession? session = __instance.Session;
        __state =
            CanPatch
            && RegisterGoods.OwnsGoods(__instance)
            && session is not null
            && it != null
            && it.product != null
            && (uint)it.line < (uint)session.Lines.Count
            && !session.Lines[it.line].scanned
                ? new(__instance, session, session.Lines[it.line], it)
                : null;
        if (__state is not null)
        {
            s_scan = __state;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Post-scan recovery preserves any primary checkout error."
    )]
    private static Exception? AfterScan(
        Register __instance,
        CounterItem? it,
        bool __runOriginal,
        ScanTransition? __state,
        Exception? __exception
    )
    {
        if (__state is null)
        {
            return __exception;
        }

        try
        {
            if (__exception is not null || HasForeignHooks(NativeScan))
            {
                __state.Validation = null;
            }

            ReconcileScan(__instance, it, __runOriginal, __state);
        }
        catch (Exception error)
        {
            if (__exception is null)
            {
                return error;
            }

            __exception.Data["CounterGoodsLayout.ScanRecovery"] = error;
        }
        finally
        {
            __state.Validation = null;
            s_scan = __state.Previous;
        }

        return __exception;
    }

    private static void ReconcileScan(
        Register register,
        CounterItem? item,
        bool ran,
        ScanTransition scan
    )
    {
        if (
            CanPatch
            && ran
            && scan.Line.scanned
            && ReferenceEquals(scan.Session, register.Session)
            && item != null
            && ReferenceEquals(item, scan.Item)
            && item.line == scan.Index
            && (uint)item.line < (uint)scan.Session.Lines.Count
            && ReferenceEquals(item.product, scan.Product)
            && ReferenceEquals(scan.Line, scan.Session.Lines[item.line])
        )
        {
            if (scan.ForeignMotion || !CounterMoveAdapter.CaptureMotion(item).Matches(scan.Motion))
            {
                RegisterGoods.Clear(register);
                return;
            }

            RegisterGoods.Scan(register, item);
            if (
                !RegisterGoods.OwnsGoods(register)
                && ReferenceEquals(scan.Session, register.Session)
                && ReferenceEquals(item.product, scan.Product)
                && CounterMoveAdapter.CaptureMotion(item).Matches(scan.Motion)
                && scan.DeferredGo is { } deferred
            )
            {
                scan.DeferredGo = null;
                CounterMove.Go(
                    deferred.Object,
                    deferred.Position,
                    deferred.Rotation,
                    deferred.Time,
                    deferred.Delay,
                    deferred.Lift
                );
            }
        }
    }

    private static void BeforeClear(Register __instance, out CheckoutSession? __state)
    {
        InvalidateScanValidation();
        __state = __instance.Session;
    }

    private static void AfterClear(
        Register __instance,
        bool __runOriginal,
        CheckoutSession? __state
    )
    {
        if (CanPatch && __runOriginal && __state is not null && __instance.Session is null)
        {
            RegisterGoods.Clear(__instance);
        }
    }

    private static List<CodeInstruction> ScanHandoff(IEnumerable<CodeInstruction> instructions) =>
        PatchInstructions.Rewrite(
            instructions,
            s_admission,
            nameof(ScanHandoff),
            RewriteScanHandoff
        );

    private static List<CodeInstruction> RewriteScanHandoff(List<CodeInstruction> body)
    {
        MethodInfo scan = AccessTools.DeclaredMethod(
            typeof(CheckoutSession),
            nameof(CheckoutSession.Scan)
        );
        MethodInfo stop = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Stop));
        MethodInfo go = AccessTools.DeclaredMethod(typeof(CounterMove), nameof(CounterMove.Go));
        int scanIndex = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(scan),
            "checkout line commit"
        );
        int stopIndex = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(stop),
            "checkout stop before bagging"
        );
        int goIndex = PatchInstructions.RequireSingle(
            body,
            code => code.Calls(go),
            "checkout bagging move"
        );
        PatchInstructions.Require(
            stopIndex > scanIndex
                && goIndex > stopIndex
                && body[scanIndex + 1].opcode.FlowControl == FlowControl.Cond_Branch,
            "checkout scan and stop order"
        );
        for (int i = body.Count - 1; i > goIndex; i--)
        {
            if (body[i].operand is MethodInfo callback && callback.Name is "Beep" or "OnAllScanned")
            {
                PatchInstructions.InsertBefore(
                    body,
                    i,
                    PatchInstructions.Call(InvalidateScanValidation)
                );
            }
        }

        body[goIndex].ReplaceWithCall(GoAtScan);
        body[stopIndex].ReplaceWithCall(StopAtScan);
        PatchInstructions.InsertBefore(
            body,
            stopIndex,
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldarg_1)
        );
        return body;
    }

    private static void StopAtScan(GameObject go, Register register, CounterItem item)
    {
        ScanTransition? scan = s_scan;
        bool matchesScan =
            scan is not null
            && ReferenceEquals(scan.Register, register)
            && ReferenceEquals(scan.Item, item);
        if (matchesScan)
        {
            scan!.ForeignMotion = !CounterMoveAdapter.CaptureMotion(item).Matches(scan.Motion);
            if (scan.ForeignMotion)
            {
                InvalidateScanValidation();
                return;
            }
        }

        if (CanPatch)
        {
            RegisterGoods.StopAtScan(go, register, item);
        }
        else
        {
            CounterMove.Stop(go);
        }

        if (matchesScan && HasForeignHooks(NativeStop))
        {
            InvalidateScanValidation();
        }
    }

    private static CounterMove? GoAtScan(
        GameObject go,
        Vector3 to,
        Quaternion rotation,
        float time,
        float delay,
        float lift
    )
    {
        ScanTransition? scan = s_scan;
        if (
            scan is { } active
            && (active.ForeignMotion || RegisterGoods.HasLayoutMotion(active.Register, active.Item))
            && ReferenceEquals(active.Item.gameObject, go)
        )
        {
            if (!active.ForeignMotion)
            {
                active.DeferredGo = new NativeBagMove(go, to, rotation, time, delay, lift);
            }

            return null;
        }

        CounterMove? move = CounterMove.Go(go, to, rotation, time, delay, lift);
        if (scan is not null && ReferenceEquals(scan.Item.gameObject, go))
        {
            scan.Motion = CounterMoveAdapter.CaptureMotion(scan.Item);
            if (HasForeignHooks(NativeGo))
            {
                InvalidateScanValidation();
            }
        }

        return move;
    }
}
