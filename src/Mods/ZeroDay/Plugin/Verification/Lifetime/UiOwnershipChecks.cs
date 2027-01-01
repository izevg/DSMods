using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DojinshiShop.ModsBase.Runtime.Verification.World;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using Hshop.Game;
using Hshop.Game.Depth;
using Hshop.Tcg;
using Hshop.UI;
using Hshop.UI.Depth;
using Hshop.UI.ViewModels;
using Hshop.UI.ViewModels.Depth;
using UnityEngine;
using UnityEngine.UIElements;

namespace DojinshiShop.ZeroDay.Verification;

internal sealed partial class LifetimeRegressionChecks
{
    private IEnumerator RunNaturalDisableEnableCheck(HsUIRoot root, Func<int> readFires)
    {
        int beforeDisable = CountScreenChangedListeners(root);
        RecordCycleScreensAndZoomed(root, includeRootOwnedHud: true);
        VisualElement? prevGuide = FindGuideLayer(root);
        VisualElement? prevHud = root.Hud?.HudElement;

        root.enabled = false;
        yield return null;
        int whileDisabled = CountScreenChangedListeners(root);
        bool depthInvalidated =
            !DepthHub.Installed
            && (DepthGame.Instance == null || DepthGame.Instance.installedNav == null);
        bool outgoingZoomReleased =
            (prevGuide == null || !HsUiScale.keeps.ContainsKey(prevGuide))
            && (prevHud == null || !HsUiScale.keeps.ContainsKey(prevHud));

        root.enabled = true;
        yield return WaitForNaturalDepthReinstall(root);
        if (_cycleError != null)
        {
            yield break;
        }

        bool postReenableOk = ExerciseRebuiltDepthAndHud(root, beforeDisable, readFires);
        _disableEnablePassed =
            whileDisabled == 1 && depthInvalidated && outgoingZoomReleased && postReenableOk;
    }

    private IEnumerator WaitForNaturalDepthReinstall(HsUIRoot root)
    {
        for (int frame = 0; frame < 30; frame++)
        {
            yield return null;
            if (
                DepthHub.Installed
                && DepthGame.Instance != null
                && ReferenceEquals(DepthGame.Instance.installedNav, root)
            )
            {
                yield break;
            }
        }

        _cycleError =
            "DepthUi did not naturally reinstall after same-root HsUIRoot disable/re-enable.";
    }

    private static bool ExerciseRebuiltDepthAndHud(
        HsUIRoot root,
        int beforeDisable,
        Func<int> readFires
    )
    {
        AssertSingleHudAndScreenPairs(root);

        bool pcOpened = DepthGame.Instance.OpenPc("furniture") && root.IsOpen((UiScreen)201);
        root.Close((UiScreen)201);
        bool desktopOpened = DepthGame.Instance.OpenDesktop() && root.IsOpen((UiScreen)202);
        root.Close((UiScreen)202);
        bool hudHealthy =
            root.Hud != null
            && root.Hud.Root.panel != null
            && root.Hud.HudElement != null
            && HsUiScale.keeps.ContainsKey(root.Hud.HudElement);

        root.GetScreen(UiScreen.Pause);
        int afterEnable = CountScreenChangedListeners(root);
        root.Open(UiScreen.Pause);
        root.Close(UiScreen.Pause);
        return pcOpened
            && desktopOpened
            && hudHealthy
            && afterEnable <= beforeDisable + 2
            && readFires() > 0;
    }

    internal void AssertUiLifecycle()
    {
        VerificationAssert.That(_cycleError == null, $"Title/reload cycle failed: {_cycleError}");
        HsUIRoot? root = UiHub.Nav as HsUIRoot;
        VerificationAssert.That(root != null, "HsUIRoot missing after reload cycles.");
        VerificationAssert.That(
            _disableEnablePassed,
            "Natural same-root HsUIRoot disable/enable failed DepthUi reinstall, screen open, HUD or listener cleanup."
        );
        VerificationAssert.That(
            _thirdPartyPreserved,
            "Third-party ScreenChanged listener was lost across reload cycles."
        );
        VerificationAssert.That(
            _unrelatedScalePreserved,
            "Unrelated HsUiScale.keeps entry was not preserved across reload cycles."
        );

        AssertSingleHudAndScreenPairs(root!);

        int firstPostCycleCount =
            _listenerCounts.Count > 1 ? _listenerCounts[1] : _listenerCounts[0];
        int finalCount = _listenerCounts[_listenerCounts.Count - 1];
        VerificationAssert.That(
            finalCount <= firstPostCycleCount + 1,
            $"ScreenChanged listener count grew across reload cycles ({string.Join(",", _listenerCounts)})."
        );

        int firstPostCycleKeeps = _keepsCounts.Count > 1 ? _keepsCounts[1] : _keepsCounts[0];
        int finalKeeps = _keepsCounts[_keepsCounts.Count - 1];
        VerificationAssert.That(
            finalKeeps <= firstPostCycleKeeps + 2,
            $"HsUiScale.keeps registry grew across reload cycles ({string.Join(",", _keepsCounts)})."
        );

        AssertNoRetainedOutgoingElements();
        AssertNoRetainedOutgoingScreenListeners(root!);
    }

    private void AssertNoRetainedOutgoingElements()
    {
        for (int i = 0; i < _outgoingZoomed.Count; i++)
        {
            if (_outgoingZoomed[i].TryGetTarget(out VisualElement? oldEl) && oldEl != null)
            {
                VerificationAssert.That(
                    oldEl.panel == null,
                    $"Outgoing VisualElement '{oldEl.name}' remained attached to a panel."
                );
                VerificationAssert.That(
                    !HsUiScale.keeps.ContainsKey(oldEl),
                    $"Outgoing VisualElement '{oldEl.name}' remained strongly rooted in HsUiScale.keeps."
                );
            }
        }
    }

    private static void AssertSingleHudAndScreenPairs(HsUIRoot root)
    {
        int overlays = 0;
        int guides = 0;
        for (int i = 0; i < root.HudLayer.childCount; i++)
        {
            VisualElement child = root.HudLayer[i];
            if (child is PlacementOverlay)
            {
                overlays++;
            }
            else if (
                string.Equals(child.name, "guide-layer", StringComparison.Ordinal)
                || child.Q<GuidePlate>() != null
            )
            {
                guides++;
            }
        }

        VerificationAssert.That(overlays == 1, $"Expected 1 PlacementOverlay, found {overlays}.");
        VerificationAssert.That(guides == 1, $"Expected 1 GuidePlate layer, found {guides}.");

        int depthPcRoots = 0;
        int desktopRoots = 0;
        for (int i = 0; i < root.ScreenLayer.childCount; i++)
        {
            VisualElement child = root.ScreenLayer[i];
            if (child.ClassListContains("screen-depthpc"))
            {
                depthPcRoots++;
            }
            else if (child.ClassListContains("screen-pcdesktop"))
            {
                desktopRoots++;
            }
        }

        VerificationAssert.That(
            depthPcRoots == 1 && desktopRoots == 1,
            $"Expected 1 active Depth screen pair, found pc={depthPcRoots}, desktop={desktopRoots}."
        );
    }

    private void RecordCycleScreensAndZoomed(HsUIRoot root, bool includeRootOwnedHud)
    {
        if (root.screens.TryGetValue((UiScreen)201, out HsScreen pc) && pc != null)
        {
            _outgoingScreens.Add(new WeakReference<HsScreen>(pc));
        }

        if (root.screens.TryGetValue((UiScreen)202, out HsScreen desktop) && desktop != null)
        {
            _outgoingScreens.Add(new WeakReference<HsScreen>(desktop));
        }

        if (includeRootOwnedHud)
        {
            if (root.Hud?.HudElement != null)
            {
                _outgoingZoomed.Add(new WeakReference<VisualElement>(root.Hud.HudElement));
            }

            if (root.Bubbles?.Root != null)
            {
                _outgoingZoomed.Add(new WeakReference<VisualElement>(root.Bubbles.Root));
            }

            if (root.Speech?.Root != null)
            {
                _outgoingZoomed.Add(new WeakReference<VisualElement>(root.Speech.Root));
            }
        }

        for (int i = 0; i < root.HudLayer.childCount; i++)
        {
            VisualElement child = root.HudLayer[i];
            if (
                child is PlacementOverlay
                || string.Equals(child.name, "guide-layer", StringComparison.Ordinal)
            )
            {
                _outgoingZoomed.Add(new WeakReference<VisualElement>(child));
            }
        }
    }

    private static VisualElement? FindGuideLayer(HsUIRoot root)
    {
        for (int i = 0; i < root.HudLayer.childCount; i++)
        {
            VisualElement child = root.HudLayer[i];
            if (string.Equals(child.name, "guide-layer", StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    private void AssertNoRetainedOutgoingScreenListeners(HsUIRoot root)
    {
        var liveTargets = new HashSet<object>();
        if (ScreenChangedField.GetValue(root) is Delegate multicast)
        {
            Delegate[] list = multicast.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Target != null)
                {
                    liveTargets.Add(list[i].Target!);
                }
            }
        }

        for (int i = 0; i < _outgoingScreens.Count; i++)
        {
            if (_outgoingScreens[i].TryGetTarget(out HsScreen? oldScreen) && oldScreen != null)
            {
                VerificationAssert.That(
                    !liveTargets.Contains(oldScreen),
                    $"Outgoing {oldScreen.GetType().Name} is still subscribed to ScreenChanged."
                );
                VerificationAssert.That(
                    oldScreen.Root.panel == null,
                    $"Outgoing {oldScreen.GetType().Name} Root is still attached to panel."
                );
            }
        }
    }

    private static int CountScreenChangedListeners(HsUIRoot root) =>
        ScreenChangedField.GetValue(root) is Delegate multicast
            ? multicast.GetInvocationList().Length
            : 0;
}
