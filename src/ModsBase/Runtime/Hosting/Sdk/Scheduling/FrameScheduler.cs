using System;
using System.Collections.Generic;
using System.Diagnostics;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Scheduling;

internal sealed class FrameScheduler(
    double frameBudgetMs = 1.35,
    Func<int>? getFrame = null,
    Func<long>? getTimestamp = null
)
{
    private const int MaxJobsPerOwner = 32;

    private readonly object _gate = new();
    private readonly CooperativeFrameBudget _budget = new(frameBudgetMs);
    private readonly Func<int> _getFrame = getFrame ?? (static () => Time.frameCount);
    private readonly Func<long> _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
    private readonly Dictionary<(string Owner, NamespacedId Job), Entry> _entries = [];

    private sealed class Entry(ScopedScheduler ownerScope)
    {
        internal ScopedScheduler OwnerScope { get; } = ownerScope;
        internal CooperativeFrameBudget.Participant Participant { get; } = new();
        internal object RequestToken { get; } = new();
    }

    internal int ActiveEntryCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    internal IScheduler CreateScoped(string ownerModId, TeardownScope scope, Func<bool> isOpen) =>
        new ScopedScheduler(this, ownerModId, scope, isOpen);

    private PortStatus TryRunCore(
        string ownerModId,
        NamespacedId job,
        double minimumMs,
        FrameStep step,
        ScopedScheduler ownerScope
    )
    {
        if (job.IsDefault || step is null || !double.IsFinite(minimumMs) || minimumMs < 0.0)
        {
            return PortStatus.Invalid;
        }

        if (!TryAcquireEntry(ownerModId, job, ownerScope, out Entry? entry))
        {
            return PortStatus.Denied;
        }

        int frame = _getFrame();
        double granted;
        lock (_gate)
        {
            if (!_budget.CanAcquireWork(frame, entry!.Participant, entry.RequestToken))
            {
                _budget.DeferWork(frame, entry.Participant);
                return PortStatus.Busy;
            }

            granted = _budget.AcquireWork(
                frame,
                entry.Participant,
                entry.RequestToken,
                priority: false
            );
            if (granted < minimumMs || granted <= 0.0)
            {
                _budget.DeferWork(frame, entry.Participant);
                return PortStatus.Busy;
            }
        }

        long start = _getTimestamp();
        bool completed = false;
        try
        {
            completed = step(granted);
            return PortStatus.Ready;
        }
        finally
        {
            double elapsedMs = (_getTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            ScopedScheduler? releaseScope = null;
            lock (_gate)
            {
                _budget.RecordElapsed(elapsedMs);
                _budget.TrackWork(entry.Participant, pending: !completed);
                if (completed && _entries.Remove((ownerModId, job), out Entry? removed))
                {
                    releaseScope = removed.OwnerScope;
                }
            }

            releaseScope?.Untrack(job);
        }
    }

    private bool TryAcquireEntry(
        string ownerModId,
        NamespacedId job,
        ScopedScheduler ownerScope,
        out Entry? entry
    )
    {
        var key = (ownerModId, job);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out entry))
            {
                return true;
            }

            int owned = 0;
            foreach (var existing in _entries.Keys)
            {
                if (string.Equals(existing.Owner, ownerModId, StringComparison.Ordinal))
                {
                    owned++;
                }
            }

            if (owned >= MaxJobsPerOwner)
            {
                entry = null;
                return false;
            }

            entry = new Entry(ownerScope);
            _entries.Add(key, entry);
        }

        ownerScope.Track(job);
        return true;
    }

    private void CancelCore(string ownerModId, NamespacedId job)
    {
        ScopedScheduler? releaseScope = null;
        lock (_gate)
        {
            if (_entries.Remove((ownerModId, job), out Entry? entry))
            {
                entry.Participant.Cancel();
                _budget.TrackWork(entry.Participant, pending: false);
                releaseScope = entry.OwnerScope;
            }
        }

        releaseScope?.Untrack(job);
    }

    private sealed class ScopedScheduler : IScheduler
    {
        private readonly FrameScheduler _scheduler;
        private readonly string _ownerModId;
        private readonly Func<bool> _isOpen;
        private readonly object _gate = new();
        private readonly HashSet<NamespacedId> _ownedJobs = [];

        internal ScopedScheduler(
            FrameScheduler scheduler,
            string ownerModId,
            TeardownScope scope,
            Func<bool> isOpen
        )
        {
            _scheduler = scheduler;
            _ownerModId = ownerModId;
            _isOpen = isOpen;
            scope.Register(CancelAll);
        }

        public PortStatus TryRun(NamespacedId job, double minimumMs, FrameStep step) =>
            !_isOpen()
                ? PortStatus.WrongPhase
                : _scheduler.TryRunCore(_ownerModId, job, minimumMs, step, this);

        public void Cancel(NamespacedId job)
        {
            if (_isOpen())
            {
                _scheduler.CancelCore(_ownerModId, job);
            }
        }

        internal void Track(NamespacedId job)
        {
            lock (_gate)
            {
                _ownedJobs.Add(job);
            }
        }

        internal void Untrack(NamespacedId job)
        {
            lock (_gate)
            {
                _ownedJobs.Remove(job);
            }
        }

        private void CancelAll()
        {
            NamespacedId[] jobs;
            lock (_gate)
            {
                if (_ownedJobs.Count == 0)
                {
                    return;
                }

                jobs = new NamespacedId[_ownedJobs.Count];
                _ownedJobs.CopyTo(jobs);
                _ownedJobs.Clear();
            }

            for (int i = 0; i < jobs.Length; i++)
            {
                _scheduler.CancelCore(_ownerModId, jobs[i]);
            }
        }
    }
}
