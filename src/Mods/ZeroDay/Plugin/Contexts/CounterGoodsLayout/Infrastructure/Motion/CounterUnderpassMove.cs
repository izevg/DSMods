using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

/// <summary>
/// Drives a single participant along a synchronized 3-phase <see cref="CounterUnderpassPlan"/>
/// or a delayed checked vertical reveal, with a lightweight FIFO queue so rapid scans never
/// clobber an in-progress flight or lift track.
/// </summary>
internal sealed class CounterUnderpassMove : MonoBehaviour
{
    [StructLayout(LayoutKind.Auto)]
    private readonly struct ScheduledTrack(
        Register register,
        CounterProductGeometry geometry,
        CounterUnderpassPlan? plan,
        int trackIndex,
        float startDelay,
        float duration,
        Vector3 revealStartPos,
        Vector3 finalPos,
        Quaternion finalRot,
        bool allowLegacyWhileDelayed
    )
    {
        internal Register Register { get; } = register;
        internal CounterProductGeometry Geometry { get; } = geometry;
        internal CounterUnderpassPlan? Plan { get; } = plan;
        internal int TrackIndex { get; } = trackIndex;
        internal float StartDelay { get; } = startDelay;
        internal float Duration { get; } = duration;
        internal Vector3 RevealStartPos { get; } = revealStartPos;
        internal Vector3 FinalPos { get; } = finalPos;
        internal Quaternion FinalRot { get; } = finalRot;
        internal bool AllowLegacyWhileDelayed { get; } = allowLegacyWhileDelayed;
        internal bool IsVerticalReveal => Plan is null;

        internal ScheduledTrack WithStartDelay(float delay) =>
            new(
                Register,
                Geometry,
                Plan,
                TrackIndex,
                delay,
                Duration,
                RevealStartPos,
                FinalPos,
                FinalRot,
                AllowLegacyWhileDelayed
            );
    }

    private List<ScheduledTrack>? _queue;
    private ScheduledTrack _current;
    private bool _hasCurrent;
    private float _delayRemaining;
    private float _elapsed;
    private CounterMoveAdapter.MotionIdentity _legacy;
    private (Vector3 Position, Quaternion Rotation) _lastPose;

    internal static CounterUnderpassMove StartIncoming(
        GameObject go,
        Register register,
        CounterProductGeometry geometry,
        CounterUnderpassPlan plan,
        (Vector3 Position, Quaternion Rotation) finalPose,
        float startDelay = 0f
    ) =>
        StartOrEnqueue(
            go,
            new ScheduledTrack(
                register,
                geometry,
                plan,
                trackIndex: -1,
                Mathf.Max(0f, startDelay),
                plan.TotalDuration,
                revealStartPos: default,
                finalPose.Position,
                finalPose.Rotation,
                allowLegacyWhileDelayed: false
            ),
            cancelExisting: true
        );

    internal static CounterUnderpassMove StartUpper(
        GameObject go,
        Register register,
        CounterProductGeometry geometry,
        CounterUnderpassPlan plan,
        int trackIndex,
        (Vector3 Position, Quaternion Rotation) finalPose,
        float startDelay = 0f,
        bool allowPendingLegacyMove = false
    ) =>
        StartOrEnqueue(
            go,
            new ScheduledTrack(
                register,
                geometry,
                plan,
                trackIndex,
                Mathf.Max(0f, startDelay),
                plan.TotalDuration,
                revealStartPos: default,
                finalPose.Position,
                finalPose.Rotation,
                allowLegacyWhileDelayed: allowPendingLegacyMove && startDelay > 0f
            ),
            cancelExisting: !allowPendingLegacyMove
        );

    internal static CounterUnderpassMove StartVerticalReveal(
        GameObject go,
        Register register,
        Vector3 startPos,
        (Vector3 Position, Quaternion Rotation) finalPose,
        float duration,
        float startDelay = 0f
    ) =>
        StartOrEnqueue(
            go,
            new ScheduledTrack(
                register,
                default,
                plan: null,
                trackIndex: -1,
                Mathf.Max(0f, startDelay),
                Mathf.Max(0.01f, duration),
                startPos,
                finalPose.Position,
                finalPose.Rotation,
                allowLegacyWhileDelayed: false
            ),
            cancelExisting: true
        );

    internal static float GetRemainingTime(GameObject? go)
    {
        if (
            go == null
            || !go.TryGetComponent(out CounterUnderpassMove move)
            || !move.enabled
            || !move._hasCurrent
        )
        {
            return 0f;
        }

        float remaining =
            Mathf.Max(0f, move._delayRemaining)
            + Mathf.Max(0f, move._current.Duration - move._elapsed);
        if (move._queue is not null)
        {
            for (int i = 0; i < move._queue.Count; i++)
            {
                remaining += move._queue[i].StartDelay + move._queue[i].Duration;
            }
        }

        return remaining;
    }

    internal static void Cancel(GameObject? go)
    {
        if (go != null && go.TryGetComponent(out CounterUnderpassMove move))
        {
            Cancel(move);
        }
    }

    internal static void Cancel(CounterUnderpassMove? move)
    {
        if (move != null)
        {
            move._queue?.Clear();
            move._hasCurrent = false;
            move.enabled = false;
        }
    }

    internal static void FinishIfPending(GameObject? go)
    {
        if (go != null && go.TryGetComponent(out CounterUnderpassMove move) && move.enabled)
        {
            if (move._hasCurrent)
            {
                ScheduledTrack last = move._queue is { Count: > 0 }
                    ? move._queue[^1]
                    : move._current;
                go.transform.SetPositionAndRotation(last.FinalPos, last.FinalRot);
            }

            move._queue?.Clear();
            move._hasCurrent = false;
            move.enabled = false;
        }
    }

    internal bool OwnsActiveTrack => enabled && _hasCurrent && StillOwnsMotion();

    internal void ResyncLegacyAfterSupersededGo() =>
        _legacy = CounterMoveAdapter.CaptureMove(gameObject);

    internal bool TryFinishOwnedTrack()
    {
        if (!OwnsActiveTrack)
        {
            return false;
        }

        FinishIfPending(gameObject);
        return true;
    }

    internal static bool IsMoving(GameObject? go) =>
        go != null && go.TryGetComponent(out CounterUnderpassMove move) && move.enabled;

    internal void Update() => AdvanceFrame(Time.frameCount, Time.deltaTime);

    internal void AdvanceFrame(int frame, float dt)
    {
        if (!_hasCurrent || !RegisterGoods.AdvanceUnderpasses(_current.Register, frame, dt))
        {
            Cancel(this);
        }
    }

    internal void AdvanceTrack(float dt)
    {
        if (!_hasCurrent || !TryGetComponent<CounterItem>(out _))
        {
            Cancel(this);
            return;
        }

        bool waitingForLegacy = _delayRemaining > 0f && _current.AllowLegacyWhileDelayed;
        if (!waitingForLegacy && CounterMove.Moving(gameObject))
        {
            Cancel(this);
            return;
        }

        Step(dt);
    }

    private void Step(float dt)
    {
        if (_hasCurrent && !StillOwnsMotion())
        {
            Cancel(this);
            return;
        }

        while (_hasCurrent)
        {
            if (_delayRemaining > 0f)
            {
                _delayRemaining -= dt;
                if (_delayRemaining > 0f)
                {
                    return;
                }

                dt = -_delayRemaining;
                _delayRemaining = 0f;
                if (!RegisterGoods.PermitDelayedLaunch(_current.Register))
                {
                    Cancel(this);
                    return;
                }

                FinishLingeringLegacyMoveIfAllowed();
            }

            _elapsed += dt;
            if (_elapsed < _current.Duration)
            {
                ApplyCurrentPose();
                _lastPose = CounterMoveAdapter.ActualPose(transform);
                return;
            }

            dt = _elapsed - _current.Duration;
            transform.SetPositionAndRotation(_current.FinalPos, _current.FinalRot);
            if (!TryAdvanceQueue())
            {
                _hasCurrent = false;
                enabled = false;
                return;
            }

            if (dt <= 0f)
            {
                return;
            }
        }

        enabled = false;
    }

    private bool StillOwnsMotion()
    {
        CounterMoveAdapter.MotionIdentity current = CounterMoveAdapter.CaptureMove(gameObject);
        bool waitingForLegacy = _delayRemaining > 0f && _current.AllowLegacyWhileDelayed;
        if (waitingForLegacy && RegisterGoods.TracksMove(_current.Register, gameObject, current))
        {
            _legacy = current;
        }

        if (!_legacy.Matches(current))
        {
            return false;
        }

        if (waitingForLegacy)
        {
            return true;
        }

        return (current.Move == null || !current.Move.enabled)
            && CounterMoveAdapter.ActualPose(transform).Equals(_lastPose);
    }

    private void FinishLingeringLegacyMoveIfAllowed()
    {
        if (
            _current.AllowLegacyWhileDelayed
            && _legacy.Matches(CounterMoveAdapter.CaptureMove(gameObject))
        )
        {
            CounterMove.Stop(gameObject);
            CounterMovePath.Cancel(gameObject);
        }
    }

    private bool TryAdvanceQueue()
    {
        if (_queue is null || _queue.Count == 0)
        {
            return false;
        }

        ScheduledTrack next = _queue[0];
        _queue.RemoveAt(0);
        ActivateTrack(next);
        return true;
    }

    private void ApplyCurrentPose()
    {
        if (_current.IsVerticalReveal)
        {
            float frac = Mathf.Clamp01(_elapsed / _current.Duration);
            float inv = 1f - frac;
            float eased = 1f - inv * inv * inv;
            Vector3 pos = Vector3.LerpUnclamped(_current.RevealStartPos, _current.FinalPos, eased);
            transform.SetPositionAndRotation(pos, _current.FinalRot);
            return;
        }

        CounterUnderpassPlan plan = _current.Plan!;
        if (_current.TrackIndex < 0 && plan.IsDeferredTargetReveal)
        {
            if (_elapsed >= plan.LiftDuration)
            {
                transform.SetPositionAndRotation(_current.FinalPos, _current.FinalRot);
            }

            return;
        }

        CounterPlacement sampled =
            _current.TrackIndex < 0
                ? CounterFlightPlanner.SampleUnderpassIncoming(plan, _elapsed)
                : CounterFlightPlanner.SampleUnderpassUpper(plan, _current.TrackIndex, _elapsed);
        (Vector3 sampledPos, Quaternion sampledRot) = _current.Geometry.WorldPose(
            _current.Register,
            sampled
        );
        transform.SetPositionAndRotation(sampledPos, sampledRot);
    }

    private void ActivateTrack(ScheduledTrack track)
    {
        _current = track;
        _hasCurrent = true;
        _delayRemaining = track.StartDelay;
        _elapsed = 0f;
        enabled = true;
        if (_delayRemaining <= 0f)
        {
            ApplyImmediateStartPose();
        }

        _legacy = CounterMoveAdapter.CaptureMove(gameObject);
        _lastPose = CounterMoveAdapter.ActualPose(transform);
    }

    private void ApplyImmediateStartPose()
    {
        if (_current.IsVerticalReveal)
        {
            transform.SetPositionAndRotation(_current.RevealStartPos, _current.FinalRot);
            return;
        }

        if (
            _current.TrackIndex < 0
            && _current.Plan is { IsStagedReveal: true, IsDeferredTargetReveal: false }
        )
        {
            ApplyCurrentPose();
        }
    }

    private static CounterUnderpassMove StartOrEnqueue(
        GameObject go,
        ScheduledTrack track,
        bool cancelExisting
    )
    {
        CounterUnderpassMove move =
            go.GetComponent<CounterUnderpassMove>() ?? go.AddComponent<CounterUnderpassMove>();
        if (!cancelExisting && move.enabled && move._hasCurrent)
        {
            float existingRem = GetRemainingTime(go);
            float relativeDelay = Mathf.Max(0f, track.StartDelay - existingRem);
            (move._queue ??= []).Add(track.WithStartDelay(relativeDelay));
            return move;
        }

        if (cancelExisting)
        {
            CounterMovePath.Cancel(go);
            if (go.TryGetComponent(out CounterMove legacyMove) && legacyMove.enabled)
            {
                legacyMove.enabled = false;
            }
        }

        move._queue?.Clear();
        move.ActivateTrack(track);
        return move;
    }
}
