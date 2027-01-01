using System;

namespace DojinshiShop.ZeroDay.Domain.VisibilityUi;

public static class PromoPacks
{
    public static bool Open(Func<bool> take, Func<Action, bool> start, Action refund)
    {
        if (!take())
        {
            return false;
        }

        bool credited = false;
        try
        {
            return start(() => credited = true);
        }
        finally
        {
            if (!credited)
            {
                refund();
            }
        }
    }
}
