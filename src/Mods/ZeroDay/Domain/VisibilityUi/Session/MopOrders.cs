using System;
using System.Collections.Generic;
using System.Linq;

namespace DojinshiShop.ZeroDay.Domain.VisibilityUi;

public static class MopOrders
{
    public static bool HasPendingMop(
        IEnumerable<string?> boxedFixtureDefIds,
        IEnumerable<string?> pendingOrderDefIds
    )
    {
        return boxedFixtureDefIds.Contains("mop", StringComparer.Ordinal)
            || pendingOrderDefIds.Contains("mop", StringComparer.Ordinal);
    }
}
