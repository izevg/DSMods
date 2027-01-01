using System;
using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.VisibilityUi;

public static class PriceySingles
{
    public static int CountToday<TSale>(
        IEnumerable<TSale> sales,
        int today,
        Func<TSale, int> day,
        Func<TSale, bool> isPriceySingle
    )
    {
        int count = 0;
        foreach (TSale sale in sales)
        {
            if (day(sale) == today && isPriceySingle(sale))
            {
                count++;
            }
        }

        return count;
    }

    public static bool IsOpen(int priceySoldToday)
    {
        return priceySoldToday < 3;
    }
}
