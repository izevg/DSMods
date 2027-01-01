using DojinshiShop.ZeroDay.Domain.VisibilityUi;
using Hshop;
using Hshop.UI;
using Hshop.UI.ViewModels;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class WipeAndInputPatches
{
    internal static class HideNow
    {
        internal static void Before(HsScreen __instance)
        {
            if (
                WipeClose.ShouldClose<DialogueScreen, CgGalleryScreen>(
                    __instance.IsOpen,
                    __instance
                )
            )
            {
                __instance.OnClose();
            }
        }
    }

    internal static class PadUpdate
    {
        internal static void Before()
        {
            if (!HsPad.Active)
            {
                HsInput.PadClickHeld = false;
            }
        }
    }

    internal static class PadDisable
    {
        internal static void Before(HsPadNav __instance)
        {
            if (__instance != HsPadNav.Instance)
            {
                return;
            }

            HsInput.PadClickHeld = false;
            if (!__instance.hidCursor)
            {
                return;
            }

            __instance.hidCursor = false;
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.visible = true;
            }
        }
    }
}
