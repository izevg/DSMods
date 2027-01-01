using Hshop.Game.Gacha;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class CrowdTurnPatches
{
    internal static bool Before(GachaMachine? m, ref bool __result)
    {
        if (m == null || m.waiting == null)
        {
            return true;
        }
        __result = false;
        return false;
    }
}
