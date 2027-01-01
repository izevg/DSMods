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
    private void VerifyBinderCycle(bool leaveOpenForTeardown)
    {
        TcgGame? tcg = TcgGame.Instance;
        if (tcg == null)
        {
            _binderChecksPassed = false;
            return;
        }

        tcg.OpenBinder();
        bool boundOpen = TcgBinder.Open && TcgBinder.inst != null && TcgBinder.inst.game == tcg;
        if (leaveOpenForTeardown)
        {
            _binderChecksPassed &= boundOpen;
            return;
        }

        tcg.CloseBinder();
        bool clearedClosed =
            !TcgBinder.Open && (TcgBinder.inst == null || TcgBinder.inst.game == null);
        _binderChecksPassed &= boundOpen && clearedClosed;
    }

    private IEnumerator VerifyMultiFrameTrimAndInput(TcgGame tcg)
    {
        string[] keys = ["__hs_trim_a__", "__hs_trim_b__", "__hs_trim_c__"];
        try
        {
            for (int i = 0; i < keys.Length; i++)
            {
                TcgLibrary.shown[keys[i]] = new TcgLibrary.Entry();
            }

            int startCount = TcgLibrary.shown.Count;
            tcg.quietSince = Time.unscaledTime - 120f;
            tcg.trimmed = false;

            yield return null;
            int afterFrame1 = TcgLibrary.shown.Count;
            yield return null;
            int afterFrame2 = TcgLibrary.shown.Count;
            yield return null;
            int afterFrame3 = TcgLibrary.shown.Count;

            _multiFrameTrimPassed =
                startCount - afterFrame1 == 1
                && afterFrame1 - afterFrame2 == 1
                && afterFrame2 - afterFrame3 == 1;
        }
        finally
        {
            for (int i = 0; i < keys.Length; i++)
            {
                TcgLibrary.shown.Remove(keys[i]);
            }
        }

        yield return VerifyHeldCardStickInputDelta(tcg);
    }

    private IEnumerator VerifyHeldCardStickInputDelta(TcgGame tcg)
    {
        TcgSet? firstSet = TcgSet.LoadShipped().FirstOrDefault();
        if (firstSet == null || firstSet.cards.Count == 0)
        {
            _heldCardStickDeltaPassed = false;
            yield break;
        }

        TcgPull samplePull = new(firstSet.cards[0], false);
        tcg.collection.AddPulls([samplePull]);
        tcg.OpenBinder();
        yield return null;
        yield return null;

        TcgBinder3D? active = TcgBinder3D.Active;
        if (active == null || TcgBinder.inst == null)
        {
            tcg.CloseBinder();
            _heldCardStickDeltaPassed = false;
            yield break;
        }

        _heldCardStickDeltaPassed = MeasureHeldCardStickDelta(tcg, active, samplePull.Key);
    }

    private static bool MeasureHeldCardStickDelta(TcgGame tcg, TcgBinder3D active, string key)
    {
        string? savedInspect = TcgBinder.inst.inspect;
        int savedHeldIndex = active.heldIndex;
        Vector2 savedHeldRot = active.heldRot;
        int savedFrame = HsPad.frame;
        bool savedActive = HsPad.active;
        bool savedSuspended = HsPad.Suspended;
        Vector2 savedLookRaw = HsPad.lookRaw;
        try
        {
            TcgBinder.inst.inspect = key;
            active.heldIndex = 0;
            active.heldRot = Vector2.zero;

            HsPad.frame = Time.frameCount;
            HsPad.Suspended = false;
            HsPad.active = true;
            HsPad.lookRaw = new Vector2(0.8f, 0f);

            Vector2 look = HsPad.Look;
            float expectedDeltaX = -look.x * look.magnitude * 420f * Time.unscaledDeltaTime * 0.35f;
            TcgPad[] pads = UnityEngine.Object.FindObjectsByType<TcgPad>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None
            );
            for (int i = 0; i < pads.Length; i++)
            {
                pads[i].Update();
            }

            float observedDeltaX = active.heldRot.x;
            return pads.Length == 1
                && Mathf.Abs(expectedDeltaX) > 0.001f
                && Mathf.Abs(observedDeltaX - expectedDeltaX) <= Mathf.Abs(expectedDeltaX) * 0.05f;
        }
        finally
        {
            HsPad.frame = savedFrame;
            HsPad.active = savedActive;
            HsPad.Suspended = savedSuspended;
            HsPad.lookRaw = savedLookRaw;
            active.heldIndex = savedHeldIndex;
            active.heldRot = savedHeldRot;
            TcgBinder.inst.inspect = savedInspect;
            tcg.CloseBinder();
        }
    }

    private void VerifyOwnerGuardLive()
    {
        TcgGame? liveTcg = TcgGame.Instance;
        if (liveTcg == null)
        {
            _ownerGuardPassed = false;
            return;
        }

        var foreignShopGo = new GameObject("HsVerifyForeignShop");
        var destroyedShopGo = new GameObject("HsVerifyDestroyedShop");
        var tempTcgGo = new GameObject("HsVerifyTempTcg");
        TcgGame? savedInstance = TcgGame.Instance;
        try
        {
            foreignShopGo.SetActive(false);
            destroyedShopGo.SetActive(false);
            tempTcgGo.SetActive(false);

            ShopGame foreignShop = foreignShopGo.AddComponent<ShopGame>();
            ShopGame destroyedShop = destroyedShopGo.AddComponent<ShopGame>();
            TcgGame tempTcg = tempTcgGo.AddComponent<TcgGame>();
            UnityEngine.Object.DestroyImmediate(destroyedShopGo);

            _ownerGuardPassed = EvaluateOwnerGuardCases(
                liveTcg,
                tempTcg,
                foreignShop,
                destroyedShop
            );
        }
        finally
        {
            if (TcgGame.Instance != savedInstance)
            {
                TcgGame.Instance = savedInstance;
            }

            UnityEngine.Object.DestroyImmediate(foreignShopGo);
            UnityEngine.Object.DestroyImmediate(tempTcgGo);
        }
    }

    private static bool EvaluateOwnerGuardCases(
        TcgGame liveTcg,
        TcgGame tempTcg,
        ShopGame foreignShop,
        ShopGame destroyedShop
    )
    {
        bool currentAllowed = CardArtPatch.BeforeFreeCardArt(liveTcg);
        tempTcg.game = ShopGame.Instance;
        bool nonCurrentTcgRejected = !CardArtPatch.BeforeFreeCardArt(tempTcg);

        ShopGame originalOwner = liveTcg.game;
        try
        {
            liveTcg.game = foreignShop;
            bool foreignOwnerRejected = !CardArtPatch.BeforeFreeCardArt(liveTcg);
            liveTcg.game = destroyedShop;
            bool destroyedOwnerRejected = !CardArtPatch.BeforeFreeCardArt(liveTcg);
            return currentAllowed
                && nonCurrentTcgRejected
                && foreignOwnerRejected
                && destroyedOwnerRejected;
        }
        finally
        {
            liveTcg.game = originalOwner;
        }
    }

    internal void AssertTcgLifetime()
    {
        VerificationAssert.That(_cycleError == null, $"Title/reload cycle failed: {_cycleError}");
        TcgGame[] tcgGames = UnityEngine.Object.FindObjectsByType<TcgGame>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
        TcgPad[] tcgPads = UnityEngine.Object.FindObjectsByType<TcgPad>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
        VerificationAssert.That(
            tcgGames.Length == 1,
            $"Expected 1 live TcgGame after {ReloadCycles} cycles, found {tcgGames.Length}."
        );
        VerificationAssert.That(
            tcgPads.Length == 1,
            $"Expected 1 live TcgPad after {ReloadCycles} cycles, found {tcgPads.Length}."
        );
        VerificationAssert.That(
            TcgGame.Instance != null
                && ShopGame.Instance != null
                && TcgGame.Instance.transform.parent == ShopGame.Instance.transform,
            "TcgGame root is not parented to owning ShopGame."
        );
        VerificationAssert.That(
            _binderChecksPassed && _openBinderTeardownPassed,
            $"TcgBinder lifecycle failed (cycles={_binderChecksPassed}, openTeardown={_openBinderTeardownPassed})."
        );
        VerificationAssert.That(
            _ownerGuardPassed,
            "CardArtPatch.BeforeFreeCardArt failed current/foreign/destroyed owner guard."
        );
        VerificationAssert.That(
            _multiFrameTrimPassed,
            "Per-frame card art trim did not trim 1 entry per real Unity frame across 3 frames."
        );
        VerificationAssert.That(
            _heldCardStickDeltaPassed,
            "Held-card stick input did not produce exact 1x delta after reload cycles."
        );
    }
}
