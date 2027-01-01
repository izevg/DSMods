using System;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

/// <summary>Limits the combined work of all the planners involved in one checkout scan.</summary>
public sealed class CounterScanBudget(int maxEvaluations)
{
    private readonly int _limit = Math.Max(0, maxEvaluations);

    private int _reserved;

    public int Evaluations { get; private set; }

    private bool _admissionFailed;

    public bool Exhausted => _admissionFailed || Evaluations >= _limit - _reserved;

    /// <summary>Holds a sub-slice of the shared scan limit for mandatory post-scan reflow.</summary>
    public void HoldReserve(int evaluations) => _reserved = Math.Clamp(evaluations, 0, _limit);

    /// <summary>Releases any held sub-slice so post-scan reflow can use the remaining scan budget.</summary>
    public void ReleaseReserve()
    {
        _reserved = 0;
        _admissionFailed = false;
    }

    /// <summary>Checks that a group of dependent evaluations can finish before any plan is published.</summary>
    public bool TryAdmit(int evaluations)
    {
        if (evaluations > _limit - _reserved - Evaluations)
        {
            _admissionFailed = true;
        }

        return !_admissionFailed;
    }

    public bool TryEvaluate()
    {
        if (Exhausted)
        {
            return false;
        }

        Evaluations++;
        return true;
    }
}
