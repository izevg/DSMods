using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;
using UnityEngine;
using Offset = System.Numerics.Vector3;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static partial class RobotDrive
{
    private static Action<SkipObservation>? s_skipObserver;

    internal static IDisposable ObserveSkips(Action<SkipObservation> observer)
    {
        Action<SkipObservation>? previous = s_skipObserver;
        s_skipObserver = observer;
        return new SkipObserverScope(previous);
    }

    private static SkipCapture BeginSkipCapture(RobotVac robot, bool blockedSkip)
    {
        if (s_skipObserver == null)
        {
            return default;
        }

        Dictionary<int, float> before = new(robot.skip);
        Vector3 pos = RobotWorld.Current.GetPosition(robot);
        Vector3 target = robot.target;
        return new SkipCapture(
            active: true,
            blockedSkip: blockedSkip,
            position: new Offset(pos.x, pos.y, pos.z),
            target: new Offset(target.x, target.y, target.z),
            timeSeconds: RobotWorld.Current.TimeSeconds,
            before: before
        );
    }

    private static void EndSkipCapture(RobotVac robot, SkipCapture capture)
    {
        Action<SkipObservation>? observer = s_skipObserver;
        if (!capture.Active || observer == null)
        {
            return;
        }

        int deltaCount = 0;
        int addedKey = -1;
        float addedExpiry = 0f;
        foreach (KeyValuePair<int, float> pair in robot.skip)
        {
            if (
                !capture.Before!.TryGetValue(pair.Key, out float prevExpiry)
                || Math.Abs(prevExpiry - pair.Value) > 0.0001f
            )
            {
                deltaCount++;
                addedKey = pair.Key;
                addedExpiry = pair.Value;
            }
        }

        observer(
            new SkipObservation(
                robot,
                capture.Position,
                capture.Target,
                capture.TimeSeconds,
                capture.BlockedSkip,
                deltaCount,
                addedKey,
                addedExpiry
            )
        );
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly struct SkipObservation(
        RobotVac robot,
        Offset position,
        Offset target,
        float timeSeconds,
        bool blockedSkip,
        int deltaCount,
        int addedKey,
        float addedExpiry
    )
    {
        internal RobotVac Robot { get; } = robot;

        internal Offset Position { get; } = position;

        internal Offset Target { get; } = target;

        internal float TimeSeconds { get; } = timeSeconds;

        internal bool BlockedSkip { get; } = blockedSkip;

        internal int DeltaCount { get; } = deltaCount;

        internal int AddedKey { get; } = addedKey;

        internal float AddedExpiry { get; } = addedExpiry;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct SkipCapture(
        bool active,
        bool blockedSkip,
        Offset position,
        Offset target,
        float timeSeconds,
        Dictionary<int, float>? before
    )
    {
        internal bool Active { get; } = active;

        internal bool BlockedSkip { get; } = blockedSkip;

        internal Offset Position { get; } = position;

        internal Offset Target { get; } = target;

        internal float TimeSeconds { get; } = timeSeconds;

        internal Dictionary<int, float>? Before { get; } = before;
    }

    private sealed class SkipObserverScope(Action<SkipObservation>? previous) : IDisposable
    {
        public void Dispose() => s_skipObserver = previous;
    }
}
