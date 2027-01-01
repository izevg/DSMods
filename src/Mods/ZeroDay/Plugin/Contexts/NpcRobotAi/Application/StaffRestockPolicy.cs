using System;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi.Application;

internal static class StaffRestockPolicy
{
    internal static bool CanRestoreToSource(int present, int carried) =>
        present >= 0 && present <= int.MaxValue - carried;

    internal static int ConfirmCredit(int before, int after, int carried)
    {
        long added = (long)after - before;
        return added > 0 && added <= carried ? (int)added : 0;
    }

    internal static int RemainingInHands(int carried, int credited) =>
        Math.Max(0, carried - credited);

    internal static bool KeepsTaskQuarantined(int unresolvedCopies, bool sameTask) =>
        unresolvedCopies > 0 || sameTask;
}
