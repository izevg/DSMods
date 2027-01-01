using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.Runtime.UI;
using HarmonyLib;
using Hshop.Game.Depth;
using Hshop.UI;
using Hshop.UI.ViewModels;
using Hshop.UI.ViewModels.Depth;
using UnityEngine.UIElements;

namespace DojinshiShop.ZeroDay.Contexts.ProtonPerf;

internal static class UiLifecyclePatches
{
    private const UiScreen DepthPcScreenId = (UiScreen)201;
    private const UiScreen PcDesktopScreenId = (UiScreen)202;

    private static readonly ConditionalWeakTable<HsUIRoot, UiRootState> Roots = new();
    private static WeakReference<HsUIRoot>? s_installedDepthRoot;

    internal delegate void DepthInstallPrefix(IUiNavigator? nav, out DepthInstallSnapshot? __state);

    internal static IEnumerable<CodeInstruction> TrackScreenSubscription(
        IEnumerable<CodeInstruction> instructions
    ) =>
        PatchInstructions.Rewrite(
            instructions,
            ProtonPerfModule.Admission,
            nameof(UiLifecyclePatches) + "." + nameof(TrackScreenSubscription),
            RewriteTrackScreenSubscription
        );

    private static List<CodeInstruction> RewriteTrackScreenSubscription(List<CodeInstruction> code)
    {
        MethodInfo addScreenChanged = AccessTools.DeclaredMethod(
            typeof(HsUIRoot),
            "add_" + nameof(HsUIRoot.ScreenChanged)
        );
        int callIndex = PatchInstructions.RequireSingle(
            code,
            instruction => instruction.IsCall(addScreenChanged),
            "HsScreen..ctor ScreenChanged subscription"
        );
        code[callIndex].ReplaceWithCall(SubscribeScreenChanged);
        PatchInstructions.InsertBefore(code, callIndex, new CodeInstruction(OpCodes.Ldarg_0));
        return code;
    }

    internal static void ReleaseRoot(HsUIRoot root)
    {
        InvalidateDepthInstallIfOwned(root);
        ReleaseOwnedZoomSubtrees(root);

        if (!Roots.TryGetValue(root, out UiRootState state))
        {
            return;
        }

        Roots.Remove(root);
        using var cleanup = new TeardownScope();
        cleanup.Register(state.Dispose);
        foreach (HsScreen screen in state.ScreenHandlers.Keys)
        {
            cleanup.Register(() => ReleaseZoomSubtree(screen.Root));
        }

        state.ScreenHandlers.Clear();

        for (int i = 0; i < state.DepthOverlays.Count; i++)
        {
            VisualElement overlay = state.DepthOverlays[i];
            ReleaseZoomSubtree(overlay);
            overlay.RemoveFromHierarchy();
        }

        state.DepthOverlays.Clear();
    }

    internal static void ReleaseAllRoots()
    {
        using var cleanup = new TeardownScope();
        foreach (KeyValuePair<HsUIRoot, UiRootState> entry in Roots)
        {
            HsUIRoot root = entry.Key;
            if (root != null)
            {
                cleanup.Register(() => ReleaseRoot(root));
            }
            else
            {
                cleanup.Register(entry.Value.Dispose);
            }
        }
    }

    internal static void BeforeDepthUiInstall(IUiNavigator? nav, out DepthInstallSnapshot? __state)
    {
        __state = null;
        if (!ProtonPerfModule.CanPatch || nav is not HsUIRoot root || root.ScreenLayer == null)
        {
            return;
        }

        root.screens.TryGetValue(DepthPcScreenId, out HsScreen? priorPc);
        root.screens.TryGetValue(PcDesktopScreenId, out HsScreen? priorDesktop);
        UiRootState state = Roots.GetOrCreateValue(root);
        state.Epoch++;
        VisualElement[] priorOverlays = state.DepthOverlays.ToArray();
        int hudChildCountBefore = root.HudLayer?.childCount ?? 0;
        __state = new DepthInstallSnapshot(
            priorPc,
            priorDesktop,
            priorOverlays,
            hudChildCountBefore
        );
    }

    internal static void AfterDepthUiInstall(
        IUiNavigator? nav,
        bool __result,
        DepthInstallSnapshot? __state
    )
    {
        if (!__result || __state == null || nav is not HsUIRoot root)
        {
            return;
        }

        s_installedDepthRoot = new WeakReference<HsUIRoot>(root);
        UiRootState state = Roots.GetOrCreateValue(root);
        var installedOverlays = new List<VisualElement>(2);
        if (root.HudLayer != null)
        {
            for (int i = __state.HudChildCountBefore; i < root.HudLayer.childCount; i++)
            {
                installedOverlays.Add(root.HudLayer[i]);
            }
        }

        for (int i = 0; i < __state.PriorOverlays.Length; i++)
        {
            VisualElement overlay = __state.PriorOverlays[i];
            if (!installedOverlays.Contains(overlay))
            {
                ReleaseZoomSubtree(overlay);
                overlay.RemoveFromHierarchy();
            }
        }

        state.DepthOverlays.Clear();
        state.DepthOverlays.AddRange(installedOverlays);

        DetachReplacedScreen(root, state, DepthPcScreenId, __state.PriorPc);
        DetachReplacedScreen(root, state, PcDesktopScreenId, __state.PriorDesktop);
    }

    internal static void SubscribeScreenChanged(
        HsUIRoot root,
        Action<UiScreen, bool> handler,
        HsScreen screen
    )
    {
        if (!ProtonPerfModule.CanPatch)
        {
            root.ScreenChanged += handler;
            return;
        }

        UiRootState state = Roots.GetOrCreateValue(root);
        var weakRoot = new WeakReference<HsUIRoot>(root);
        IDisposable subscription = state.Screens.Register(
            screen,
            ZeroDayPlugin.Guid,
            screen.Id.ToString(),
            state.Epoch,
            scope =>
            {
                scope.Register(() =>
                {
                    if (weakRoot.TryGetTarget(out HsUIRoot? target))
                    {
                        target.ScreenChanged -= handler;
                    }
                });
                root.ScreenChanged += handler;
            }
        );
        state.ScreenHandlers.Add(screen, subscription);
    }

    internal static void ReleaseZoomSubtree(VisualElement? element) =>
        VisualTree.Visit(element, ReleaseZoomElement);

    private static void ReleaseOwnedZoomSubtrees(HsUIRoot root)
    {
        ReleaseZoomSubtree(root.Hud?.Root);
        ReleaseZoomSubtree(root.Bubbles?.Root);
        ReleaseZoomSubtree(root.Speech?.Root);
        if (root.screens == null)
        {
            return;
        }

        foreach (HsScreen screen in root.screens.Values)
        {
            ReleaseZoomSubtree(screen?.Root);
        }
    }

    private static void ReleaseZoomElement(VisualElement element)
    {
        HsUiScale.keeps.Remove(element);
        for (int i = HsUiScale.zoomed.Count - 1; i >= 0; i--)
        {
            if (
                !HsUiScale.zoomed[i].TryGetTarget(out VisualElement? target)
                || ReferenceEquals(target, element)
            )
            {
                HsUiScale.zoomed.RemoveAt(i);
            }
        }
    }

    private static void InvalidateDepthInstallIfOwned(HsUIRoot root)
    {
        DepthGame? depth = DepthGame.Instance;
        if (depth is not null && ReferenceEquals(depth.installedNav, root))
        {
            depth.installedNav = null;
            DepthHub.ResetInstall();
        }

        if (
            s_installedDepthRoot != null
            && s_installedDepthRoot.TryGetTarget(out HsUIRoot? installedRoot)
            && ReferenceEquals(installedRoot, root)
        )
        {
            DepthHub.ResetInstall();
            s_installedDepthRoot = null;
        }
    }

    private static void DetachReplacedScreen(
        HsUIRoot root,
        UiRootState state,
        UiScreen id,
        HsScreen? prior
    )
    {
        if (prior == null)
        {
            return;
        }

        if (root.screens.TryGetValue(id, out HsScreen current) && ReferenceEquals(current, prior))
        {
            return;
        }

        if (state.ScreenHandlers.Remove(prior, out IDisposable subscription))
        {
            subscription.Dispose();
        }

        ReleaseZoomSubtree(prior.Root);
        prior.Root?.RemoveFromHierarchy();
    }

    internal sealed class DepthInstallSnapshot(
        HsScreen? priorPc,
        HsScreen? priorDesktop,
        VisualElement[] priorOverlays,
        int hudChildCountBefore
    )
    {
        internal HsScreen? PriorPc { get; } = priorPc;

        internal HsScreen? PriorDesktop { get; } = priorDesktop;

        internal VisualElement[] PriorOverlays { get; } = priorOverlays;

        internal int HudChildCountBefore { get; } = hudChildCountBefore;
    }

    private sealed class UiRootState : IDisposable
    {
        internal Dictionary<HsScreen, IDisposable> ScreenHandlers { get; } = new();

        internal ScreenRegistry Screens { get; } = new();

        internal long Epoch { get; set; }

        internal List<VisualElement> DepthOverlays { get; } = new(2);

        public void Dispose() => Screens.Dispose();
    }
}
