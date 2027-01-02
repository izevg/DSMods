using System;
using System.Collections.Generic;

namespace DojinshiShop.ModsBase.Domain.Scheduling;

public sealed class CooperativeFrameBudget(double frameBudgetMs)
{
    private readonly List<string> _deferredLevels = new(4);
    private readonly List<Participant> _waitingWork = new(4);
    private int _frame = -1;
    private double _remainingMs;
    private string? _preferredLevel;
    private bool _preferredServedThisFrame;
    private Participant? _preferredWork;

    public bool TryAcquire(
        int frame,
        string level,
        double minRequiredMs,
        out double grantedBudgetMs
    )
    {
        BeginFrameIfNeeded(frame);
        if (ShouldYieldToPreferred(level) || _remainingMs < minRequiredMs)
        {
            EnqueueDeferred(level);
            grantedBudgetMs = 0.0;
            return false;
        }

        if (string.Equals(_preferredLevel, level, StringComparison.Ordinal))
        {
            _preferredServedThisFrame = true;
        }

        grantedBudgetMs = _remainingMs;
        return true;
    }

    public bool CanAcquireWork(int frame, Participant participant, object? request)
    {
        BeginFrameIfNeeded(frame);
        return !(
            (
                request is not null
                && participant.LastSliceFrame == frame
                && ReferenceEquals(participant.LastRequest, request)
            )
            || _remainingMs <= 0.0
            || (_preferredLevel != null && !_preferredServedThisFrame)
            || (
                _preferredWork is { Pending: true } && !ReferenceEquals(_preferredWork, participant)
            )
        );
    }

    public void DeferWork(int frame, Participant participant)
    {
        BeginFrameIfNeeded(frame);
        participant.LastRequestedFrame = frame;
        TrackWork(participant, pending: true);
    }

    public double AcquireWork(int frame, Participant participant, object request, bool priority)
    {
        BeginFrameIfNeeded(frame);
        participant.LastRequestedFrame = frame;
        if (
            (
                participant.LastSliceFrame == frame
                && ReferenceEquals(participant.LastRequest, request)
            )
            || _remainingMs <= 0.0
            || (_preferredLevel != null && !_preferredServedThisFrame)
            || (
                _preferredWork is { Pending: true } && !ReferenceEquals(_preferredWork, participant)
            )
        )
        {
            return 0.0;
        }

        _preferredWork = null;
        int peers = 0;
        foreach (Participant waiting in _waitingWork)
        {
            if (!ReferenceEquals(waiting, participant) && waiting.LastSliceFrame != frame)
            {
                peers++;
            }
        }

        participant.LastSliceFrame = frame;
        participant.LastRequest = request;
        double weight = priority ? 2.0 : 1.0;
        return _remainingMs * weight / (peers + weight);
    }

    public void TrackWork(Participant participant, bool pending)
    {
        participant.Pending = pending;
        if (!pending)
        {
            _waitingWork.Remove(participant);
        }
        else if (!_waitingWork.Contains(participant))
        {
            _waitingWork.Add(participant);
        }
    }

    public void RecordElapsed(double elapsedMs)
    {
        if (elapsedMs <= 0.0)
        {
            return;
        }

        _remainingMs = Math.Max(0.0, _remainingMs - elapsedMs);
    }

    public void ClearLevel(string level)
    {
        if (string.Equals(_preferredLevel, level, StringComparison.Ordinal))
        {
            _preferredLevel = null;
            _preferredServedThisFrame = false;
        }

        for (int i = _deferredLevels.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_deferredLevels[i], level, StringComparison.Ordinal))
            {
                _deferredLevels.RemoveAt(i);
            }
        }
    }

    private void BeginFrameIfNeeded(int frame)
    {
        if (_frame == frame)
        {
            return;
        }

        _preferredWork = null;
        for (int i = _waitingWork.Count - 1; i >= 0; i--)
        {
            Participant waiting = _waitingWork[i];
            if (!waiting.Pending || waiting.LastRequestedFrame < _frame)
            {
                _waitingWork.RemoveAt(i);
            }
            else if (waiting.LastSliceFrame < _frame)
            {
                _preferredWork = waiting;
            }
        }

        _frame = frame;
        _remainingMs = frameBudgetMs;
        _preferredServedThisFrame = false;
        if (_deferredLevels.Count > 0)
        {
            _preferredLevel = _deferredLevels[0];
            _deferredLevels.RemoveAt(0);
        }
        else
        {
            _preferredLevel = null;
        }
    }

    public sealed class Participant
    {
        internal bool Pending { get; set; }
        internal int LastSliceFrame { get; set; } = -1;
        internal int LastRequestedFrame { get; set; } = -1;
        internal object? LastRequest { get; set; }

        public void Cancel()
        {
            Pending = false;
            LastRequest = null;
        }
    }

    private bool ShouldYieldToPreferred(string level) =>
        _preferredLevel != null
        && !_preferredServedThisFrame
        && !string.Equals(_preferredLevel, level, StringComparison.Ordinal);

    private void EnqueueDeferred(string level)
    {
        for (int i = 0; i < _deferredLevels.Count; i++)
        {
            if (string.Equals(_deferredLevels[i], level, StringComparison.Ordinal))
            {
                return;
            }
        }

        _deferredLevels.Add(level);
    }
}
