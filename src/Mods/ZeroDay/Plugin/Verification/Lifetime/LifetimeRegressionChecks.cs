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
    private const int ReloadCycles = 3;

    private static readonly FieldInfo ScreenChangedField =
        typeof(HsUIRoot).GetField("ScreenChanged", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(HsUIRoot), "ScreenChanged");

    private readonly List<WeakReference<HsScreen>> _outgoingScreens = new(8);
    private readonly List<WeakReference<VisualElement>> _outgoingZoomed = new(16);
    private readonly List<int> _listenerCounts = new(5);
    private readonly List<int> _keepsCounts = new(5);
    private VisualElement? _unrelatedScaleElement;
    private bool _disableEnablePassed;
    private bool _thirdPartyPreserved;
    private bool _unrelatedScalePreserved;
    private bool _binderChecksPassed = true;
    private bool _openBinderTeardownPassed;
    private bool _multiFrameTrimPassed;
    private bool _ownerGuardPassed;
    private bool _heldCardStickDeltaPassed;
    private string? _cycleError;

    internal IEnumerator RunCycles()
    {
        HsUIRoot? root = UiHub.Nav as HsUIRoot;
        if (root == null)
        {
            _cycleError = "UiHub.Nav is not HsUIRoot.";
            yield break;
        }

        int thirdPartyFires = 0;
        void ThirdPartyListener(UiScreen screen, bool open) => thirdPartyFires++;
        root.ScreenChanged += ThirdPartyListener;

        _unrelatedScaleElement = new VisualElement { name = "__hs_verify_unrelated_zoom__" };
        HsUiScale.Zoom(_unrelatedScaleElement, 1.25f);

        try
        {
            yield return RunNaturalDisableEnableCheck(root, () => thirdPartyFires);
            if (_cycleError != null)
            {
                yield break;
            }

            yield return RunTitleReloadCycles(root);
            if (_cycleError != null)
            {
                yield break;
            }

            _listenerCounts.Add(CountScreenChangedListeners(root));
            _keepsCounts.Add(HsUiScale.keeps.Count);
            int firesBefore = thirdPartyFires;
            root.Open(UiScreen.Pause);
            root.Close(UiScreen.Pause);
            _thirdPartyPreserved = thirdPartyFires > firesBefore;
            _unrelatedScalePreserved =
                HsUiScale.keeps.TryGetValue(_unrelatedScaleElement, out float keptScale)
                && Mathf.Abs(keptScale - 1.25f) < 0.001f;

            yield return VerifyMultiFrameTrimAndInput(TcgGame.Instance!);
            VerifyOwnerGuardLive();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            yield return null;
            yield return null;
        }
        finally
        {
            root.ScreenChanged -= ThirdPartyListener;
            if (_unrelatedScaleElement != null)
            {
                UiLifecyclePatches.ReleaseZoomSubtree(_unrelatedScaleElement);
                _unrelatedScaleElement = null;
            }
        }
    }

    private IEnumerator RunTitleReloadCycles(HsUIRoot root)
    {
        for (int cycle = 0; cycle < ReloadCycles; cycle++)
        {
            RecordCycleScreensAndZoomed(root, includeRootOwnedHud: false);
            _listenerCounts.Add(CountScreenChangedListeners(root));
            _keepsCounts.Add(HsUiScale.keeps.Count);

            bool leaveOpenForTeardown = cycle == 1;
            VerifyBinderCycle(leaveOpenForTeardown);

            yield return ReloadCycleHelper.TransitionToTitle(err => _cycleError = err);
            if (_cycleError != null)
            {
                yield break;
            }

            if (leaveOpenForTeardown)
            {
                _openBinderTeardownPassed =
                    !TcgBinder.Open && (TcgBinder.inst == null || TcgBinder.inst.game == null);
            }

            yield return ReloadCycleHelper.TransitionContinue(err => _cycleError = err);
            if (_cycleError != null)
            {
                yield break;
            }
        }
    }
}
