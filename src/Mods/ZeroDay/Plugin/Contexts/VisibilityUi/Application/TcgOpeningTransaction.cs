using System;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi.Application;

internal interface IOpeningCredit
{
    bool Reserve();
    void AddPulls();
    bool VerifyCredit();
    bool SettleDebitAndVerify();
    void MarkCommitted();
    void RollBackCredit();
    void Refund();
    void Finish();
}

internal static class OpeningSettlement
{
    internal static bool TryCommit(IOpeningCredit credit)
    {
        bool committed = false;
        try
        {
            if (!credit.Reserve() || !ApplyVerifiedCredit(credit) || !credit.SettleDebitAndVerify())
            {
                return false;
            }

            credit.MarkCommitted();
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                credit.RollBackCredit();
                credit.Refund();
            }
        }

        credit.Finish();
        return true;
    }

    private static bool ApplyVerifiedCredit(IOpeningCredit credit)
    {
        credit.AddPulls();
        return credit.VerifyCredit();
    }
}

internal sealed class TcgOpeningTransaction<T>
    where T : class
{
    internal T? Current { get; private set; }

    internal bool Run(T pending, Func<bool> start, Action cleanup)
    {
        if (Current is not null)
        {
            return false;
        }

        Current = pending;
        try
        {
            return start();
        }
        finally
        {
            try
            {
                cleanup();
            }
            finally
            {
                Current = null;
            }
        }
    }
}
