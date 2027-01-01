using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class CounterMoveAdapter
{
    private static readonly ConditionalWeakTable<CounterMove, MoveGeneration> MoveGenerations =
        new();

    private sealed class MoveGeneration
    {
        internal long Number;
        internal Register? Register;
        internal (Vector3 Position, Quaternion Rotation) Origin;
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct MotionIdentity(
        CounterMove? Move,
        long Generation,
        Vector3 Target,
        Quaternion Rotation,
        float Duration,
        float Lift
    )
    {
        internal bool Matches(MotionIdentity other) =>
            ReferenceEquals(Move, other.Move)
            && Generation == other.Generation
            && Target.Equals(other.Target)
            && Rotation.Equals(other.Rotation)
            && Duration.Equals(other.Duration)
            && Lift.Equals(other.Lift);
    }

    internal static void RecordGo(CounterMove move)
    {
        MoveGeneration generation = MoveGenerations.GetOrCreateValue(move);
        generation.Number++;
        generation.Register = null;
    }

    internal static long GenerationOf(CounterMove? move) =>
        move != null && MoveGenerations.TryGetValue(move, out MoveGeneration generation)
            ? generation.Number
            : 0;

    internal static MotionIdentity CaptureMotion(CounterItem item) => CaptureMove(item.gameObject);

    internal static MotionIdentity CaptureMove(GameObject go) =>
        Identify(go.GetComponent<CounterMove>());

    internal static MotionIdentity Identify(CounterMove? move) =>
        move != null
            ? new(move, GenerationOf(move), move.to, move.r1, move.dur, move.lift)
            : default;

    internal static (Vector3 Position, Quaternion Rotation) ActualPose(Transform transform) =>
        (transform.position, transform.rotation);

    internal static bool TakeDelayedLaunch(
        CounterMove move,
        out Register register,
        out (Vector3 Position, Quaternion Rotation) origin
    )
    {
        if (
            MoveGenerations.TryGetValue(move, out MoveGeneration generation)
            && generation.Register is { } owner
        )
        {
            register = owner;
            origin = generation.Origin;
            generation.Register = null;
            return true;
        }

        register = null!;
        origin = default;
        return false;
    }

    internal static void TrackDelayedLaunch(
        CounterMove move,
        Register register,
        (Vector3 Position, Quaternion Rotation) origin
    )
    {
        MoveGeneration generation = MoveGenerations.GetOrCreateValue(move);
        generation.Register = register;
        generation.Origin = origin;
    }

    internal static void ClearDelayedLaunch(CounterMove? move)
    {
        if (move != null && MoveGenerations.TryGetValue(move, out MoveGeneration generation))
        {
            generation.Register = null;
        }
    }
}
