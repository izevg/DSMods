using System;
using System.Collections;
using Hshop.Build;
using Hshop.Game;
using Hshop.Game.Depth;
using Hshop.UI.ViewModels;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Verification.World;

internal static class ReloadCycleHelper
{
    private const float WaitTimeoutSeconds = 45f;

    internal static IEnumerator TransitionToTitle(Action<string> onError)
    {
        float settleDeadline = Time.realtimeSinceStartup + WaitTimeoutSeconds;
        while (
            (HsPlayerBoot.booting || HsBootLoader.Booting || HsBootLoader.Showing)
            && Time.realtimeSinceStartup < settleDeadline
        )
        {
            yield return null;
        }

        Action? quitToTitle = GameBootstrap.QuitToTitleUnderLoader;
        if (quitToTitle == null)
        {
            onError("GameBootstrap.QuitToTitleUnderLoader is null.");
            yield break;
        }

        quitToTitle();
        float deadline = Time.realtimeSinceStartup + WaitTimeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (
                ShopGame.Instance == null
                && !HsPlayerBoot.booting
                && !HsBootLoader.Booting
                && UiHub.Nav != null
                && UiHub.Nav.IsOpen(UiScreen.Title)
            )
            {
                yield return null;
                yield break;
            }

            yield return null;
        }

        onError("Timed out waiting for Title screen.");
    }

    internal static IEnumerator TransitionContinue(Action<string> onError)
    {
        IGameFlowModel? flow = UiHub.Flow;
        if (flow == null)
        {
            onError("UiHub.Flow is null on Title.");
            yield break;
        }

        flow.Continue();
        float deadline = Time.realtimeSinceStartup + WaitTimeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            ShopGame? shop = ShopGame.Instance;
            DepthGame? depth = DepthGame.Instance;
            if (
                shop != null
                && shop.state != null
                && !shop.Booting
                && !ShopGame.StockLoading
                && !HsPlayerBoot.booting
                && !HsBootLoader.Booting
                && !HsBootLoader.Showing
                && depth != null
                && depth.attached
                && depth.installedNav == UiHub.Nav
            )
            {
                yield return null;
                yield return null;
                yield break;
            }

            yield return null;
        }

        onError("Timed out waiting for reloaded shop.");
    }

    internal static IEnumerator ReloadViaTitle()
    {
        string? error = null;
        yield return TransitionToTitle(msg => error = msg);
        if (error != null)
        {
            throw new InvalidOperationException($"Reload TransitionToTitle failed: {error}");
        }
        yield return TransitionContinue(msg => error = msg);
        if (error != null)
        {
            throw new InvalidOperationException($"Reload TransitionContinue failed: {error}");
        }
    }
}
