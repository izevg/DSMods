using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using static DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterMoveAdapter;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static partial class RegisterGoods
{
    private static readonly ConditionalWeakTable<Register, RegisterState> States = new();

    internal static bool OwnsGoods(Register register) => States.TryGetValue(register, out _);

    [StructLayout(LayoutKind.Auto)]
    private readonly struct ActiveMotion(
        CounterItem item,
        CounterBox3D sweptEnvelope,
        CounterPlacement origin,
        CounterPlacement target,
        bool originOccupiedWhileDelayed
    )
    {
        internal CounterItem Item { get; } = item;
        internal CounterBox3D SweptEnvelope { get; } = sweptEnvelope;
        internal CounterPlacement Origin { get; } = origin;
        internal CounterPlacement Target { get; } = target;
        internal bool OriginOccupiedWhileDelayed { get; } = originOccupiedWhileDelayed;
    }

    private sealed class RegisterState(BaggingZonePacker packer)
    {
        internal BaggingZonePacker Packer { get; } = packer;
        internal CounterSurface Surface => Packer.Surface;
        internal Dictionary<int, CounterPlacement> Unscanned { get; } = [];
        internal Dictionary<int, CounterPlacement> Scanned { get; } = [];
        internal Dictionary<int, CounterPlacement> ScannedAtCounter { get; } = [];
        internal CheckoutSession? Session { get; set; }
        internal Dictionary<int, CounterItem> ItemsByLine { get; } = [];
        internal Dictionary<int, CheckoutLine> LinesByIndex { get; } = [];
        internal HashSet<int> SeenLines { get; } = [];
        internal Dictionary<int, CheckoutPose> OriginalPoses { get; } = [];
        internal Dictionary<int, CounterProductGeometry> GeometryByLine { get; } = [];
        internal Dictionary<int, ActiveMotion> ActiveMotions { get; } = [];
        internal HashSet<CounterMovePath> ActivePaths { get; } = [];
        internal HashSet<int> BagOverflow { get; } = [];
        internal HashSet<CounterUnderpassMove> ActiveUnderpasses { get; } = [];
        internal List<CounterUnderpassMove> UnderpassFrameScratch { get; } = [];
        internal int LastUnderpassFrame { get; set; } = -1;
        internal List<CounterItem> ActiveItemsScratch { get; } = [];
        internal List<(CounterItem Item, CounterPlacement Slot)> SettleCandidates { get; } = [];
        internal List<CounterItem> PendingItemsScratch { get; } = [];
        internal List<CounterItemSpec> SpecsScratch { get; } = [];
        internal List<CounterItemSpec> KeptSpecsScratch { get; } = [];
        internal List<CounterPlacement> KeptPlacementsScratch { get; } = [];
        internal List<CounterPlacement> ObstaclesScratch { get; } = [];
        internal List<CounterPlacement> UnscannedScratch { get; } = [];
        internal List<CounterPlacement> ScannedScratch { get; } = [];
        internal List<CounterPlacement> LiftedBeforeScratch { get; } = [];
        internal HashSet<int> LiftedLinesScratch { get; } = [];
        internal HashSet<int> DisplacedLinesScratch { get; } = [];
        internal List<int> PruneKeysScratch { get; } = [];
    }

    private sealed class CheckoutPose(
        (Vector3 Position, Quaternion Rotation) rest,
        (Vector3 Position, Quaternion Rotation) actual
    )
    {
        internal (Vector3 Position, Quaternion Rotation) Rest { get; } = rest;
        internal (Vector3 Position, Quaternion Rotation) Actual { get; } = actual;
        internal (Vector3 Position, Quaternion Rotation) Written { get; set; } = rest;
        internal (Vector3 Position, Quaternion Rotation) WrittenActual { get; set; } = actual;
        internal MotionIdentity Motion { get; set; }
    }

    internal static bool HasLayoutMotion(Register register, CounterItem item) =>
        States.TryGetValue(register, out RegisterState state)
        && ReferenceEquals(state.Session, register.Session)
        && HasLayoutMotion(state, item);

    private static bool HasLayoutMotion(RegisterState state, CounterItem item) =>
        state.ActiveMotions.TryGetValue(item.line, out ActiveMotion active)
        && ReferenceEquals(active.Item, item)
        && (
            item.gameObject.TryGetComponent(out CounterUnderpassMove track)
                && state.ActiveUnderpasses.Contains(track)
                && track.OwnsActiveTrack
            || (
                state.OriginalPoses.TryGetValue(item.line, out CheckoutPose pose)
                && pose.Motion.Matches(CaptureMotion(item))
                && CounterMove.Moving(item.gameObject)
            )
        );

    private static void ReleaseScannedMotion(Register register, CounterItem item)
    {
        CheckoutSession? session = register.Session;
        if (
            session is null
            || item == null
            || item.product == null
            || (uint)item.line >= (uint)session.Lines.Count
            || !session.Lines[item.line].scanned
            || !States.TryGetValue(register, out RegisterState state)
            || !ReferenceEquals(state.Session, session)
            || !state.ItemsByLine.TryGetValue(item.line, out CounterItem owner)
            || !ReferenceEquals(item, owner)
            || !CheckBasketStillOwned(register, state)
        )
        {
            return;
        }

        state.ActiveMotions.Remove(item.line);
        CancelMotionPreservingPose(item.product.gameObject, state);
    }

    internal static void CancelPaths(Register? register)
    {
        if (register is null)
        {
            return;
        }

        CancelTrackedPaths(register);
        if (register.items is null)
        {
            return;
        }

        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem item = register.items[i];
            if (item == null)
            {
                continue;
            }

            if (item.product != null)
            {
                CounterMovePath.Cancel(item.product.gameObject);
                CounterUnderpassMove.Cancel(item.product.gameObject);
            }

            CounterMovePath.Cancel(item.gameObject);
            CounterUnderpassMove.Cancel(item.gameObject);
        }
    }

    internal static void Clear(Register? register)
    {
        if (register is not null && States.TryGetValue(register, out RegisterState state))
        {
            RestoreBasket(register, state);
            CancelTrackedPaths(register);
            States.Remove(register);
        }
    }

    internal static void Drain()
    {
        foreach (Register register in States.Select(entry => entry.Key).ToArray())
        {
            Clear(register);
        }
    }

    private static void RestoreBasket(Register register, RegisterState state)
    {
        if (!ReferenceEquals(register.Session, state.Session))
        {
            return;
        }

        bool hasCommittedLayout = state.Scanned.Count > 0 && CheckBasketStillOwned(register, state);
        foreach (KeyValuePair<int, CheckoutPose> entry in state.OriginalPoses)
        {
            CounterItem item = state.ItemsByLine[entry.Key];
            CheckoutPose pose = entry.Value;
            if (
                item == null
                || !ReferenceEquals(item.register, register)
                || !ReferenceEquals(item.product, state.GeometryByLine[entry.Key].Owner)
                || item.product == null
            )
            {
                continue;
            }

            if (KeepCommittedPoseOnRelease(state, item, pose, hasCommittedLayout))
            {
                continue;
            }

            if (state.LinesByIndex[entry.Key].scanned)
            {
                if (
                    pose.Motion.Move is { started: false } move
                    && pose.Motion.Matches(CaptureMotion(item))
                )
                {
                    move.enabled = false;
                }
            }
            else if (pose.Written.Equals((item.restPos, item.restRot)))
            {
                (item.restPos, item.restRot) = pose.Rest;
                if (ReleaseOwnedMotion(item, pose))
                {
                    item.transform.SetPositionAndRotation(
                        pose.Actual.Position,
                        pose.Actual.Rotation
                    );
                }
            }
        }
    }

    private static bool KeepCommittedPoseOnRelease(
        RegisterState state,
        CounterItem item,
        CheckoutPose pose,
        bool hasCommittedLayout
    )
    {
        if (!pose.Written.Equals((item.restPos, item.restRot)))
        {
            return false;
        }

        if (TryFinishOwnedTrack(state, item))
        {
            return true;
        }

        if (
            hasCommittedLayout
            && pose.Motion.Move is { enabled: true } ownedMove
            && pose.Motion.Matches(CaptureMotion(item))
            && (ownedMove.started || pose.WrittenActual.Equals(ActualPose(item.transform)))
        )
        {
            ownedMove.enabled = false;
            item.transform.SetPositionAndRotation(item.restPos, item.restRot);
        }

        return hasCommittedLayout;
    }

    private static bool TryFinishOwnedTrack(RegisterState state, CounterItem item) =>
        item.gameObject.TryGetComponent(out CounterUnderpassMove track)
        && state.ActiveUnderpasses.Contains(track)
        && track.TryFinishOwnedTrack();

    private static bool ReleaseOwnedMotion(CounterItem item, CheckoutPose pose)
    {
        var actual = ActualPose(item.transform);
        if (!item.gameObject.TryGetComponent(out CounterMove move))
        {
            return pose.Motion.Move is null && pose.WrittenActual.Equals(actual);
        }

        if (!pose.Motion.Matches(Identify(move)))
        {
            return false;
        }

        bool stopped = !move.enabled;
        move.enabled = false;
        return ((stopped || !move.started) && pose.WrittenActual.Equals(actual))
            || (stopped && move.t >= 1f && actual.Equals((move.to, move.r1)));
    }

    private static void WriteRestPose(
        RegisterState state,
        CounterItem item,
        (Vector3 Position, Quaternion Rotation) target
    )
    {
        if (!state.OriginalPoses.TryGetValue(item.line, out CheckoutPose pose))
        {
            Transform transform = item.transform;
            var rest = (item.restPos, item.restRot);
            pose = new CheckoutPose(rest, ActualPose(transform));
            state.OriginalPoses.Add(item.line, pose);
        }

        (item.restPos, item.restRot) = pose.Written = target;
    }

    private static void TrackMotion(
        RegisterState state,
        CounterItem item,
        CounterMove? move,
        (Vector3 Position, Quaternion Rotation) origin
    )
    {
        if (state.OriginalPoses.TryGetValue(item.line, out CheckoutPose pose))
        {
            pose.WrittenActual = origin;
            pose.Motion = Identify(move);
            if (move != null && move.enabled)
            {
                CounterMoveAdapter.TrackDelayedLaunch(move, item.register, pose.WrittenActual);
            }
        }
    }

    internal static void TrackPathLeg(
        CounterItem item,
        CounterMove? move,
        (Vector3 Position, Quaternion Rotation) origin
    )
    {
        if (item.register != null && States.TryGetValue(item.register, out RegisterState state))
        {
            TrackMotion(state, item, move, origin);
        }
    }

    internal static bool AdvanceUnderpasses(Register register, int frame, float dt)
    {
        if (!States.TryGetValue(register, out RegisterState state))
        {
            return false;
        }

        if (state.LastUnderpassFrame == frame)
        {
            return true;
        }

        // One Unity callback advances every participant together. A scan or probe between
        // component callbacks must see the same frame of motion for all tracks.
        state.LastUnderpassFrame = frame;
        List<CounterUnderpassMove> tracks = state.UnderpassFrameScratch;
        tracks.AddRange(state.ActiveUnderpasses);
        try
        {
            foreach (CounterUnderpassMove motion in tracks)
            {
                if (motion != null && motion.enabled)
                {
                    motion.AdvanceTrack(dt);
                }
            }
        }
        finally
        {
            tracks.Clear();
        }

        return true;
    }

    internal static bool TracksMove(Register register, GameObject go, MotionIdentity motion) =>
        register != null
        && States.TryGetValue(register, out RegisterState state)
        && go.TryGetComponent(out CounterItem item)
        && state.OriginalPoses.TryGetValue(item.line, out CheckoutPose pose)
        && pose.Motion.Matches(motion);

    private static bool IndexBasketItems(Register register, RegisterState state)
    {
        CheckoutSession session = register.Session;
        if (register.items.Count != session.Lines.Count)
        {
            return false;
        }

        foreach (CounterItem item in register.items)
        {
            if (
                !IsBasketLine(register, item, session) || !state.ItemsByLine.TryAdd(item.line, item)
            )
            {
                return false;
            }

            CounterProductGeometry geometry = CounterProductGeometry.Read(item);
            if (
                !geometry.IsValid
                || state.GeometryByLine.Values.Any(old => ReferenceEquals(old.Owner, item.product))
                || state.LinesByIndex.Values.Any(line =>
                    ReferenceEquals(line, session.Lines[item.line])
                )
            )
            {
                return false;
            }

            state.GeometryByLine.Add(item.line, geometry);
            state.LinesByIndex.Add(item.line, session.Lines[item.line]);
        }

        return true;
    }

    private static bool IsBasketLine(Register register, CounterItem item, CheckoutSession session)
    {
        if (
            item == null
            || !ReferenceEquals(item.register, register)
            || item.product == null
            || (uint)item.line >= (uint)session.Lines.Count
            || session.Lines[item.line] is null
        )
        {
            return false;
        }

        ProductData? data = item.product.data;
        return data == null
            || string.Equals(data.id, session.Lines[item.line].productId, StringComparison.Ordinal);
    }

    private static bool CheckBasketStillOwned(Register register, RegisterState state)
    {
        CheckoutSession session = register.Session;
        CounterSurface? scene = CounterSceneReader.Read(register);
        if (
            !ReferenceEquals(session, state.Session)
            || register.items.Count != state.ItemsByLine.Count
            || session.Lines.Count != state.LinesByIndex.Count
            || scene is null
            || scene.SupportBounds != state.Surface.SupportBounds
            || scene.GoodsAnchor != state.Surface.GoodsAnchor
            || scene.BaggingAnchor != state.Surface.BaggingAnchor
            || !scene.Obstacles.SequenceEqual(state.Surface.Obstacles)
        )
        {
            return false;
        }

        state.SeenLines.Clear();
        foreach (CounterItem item in register.items)
        {
            if (
                !IsBasketLine(register, item, session)
                || !state.SeenLines.Add(item.line)
                || !ReferenceEquals(session.Lines[item.line], state.LinesByIndex[item.line])
                || !state.ItemsByLine.TryGetValue(item.line, out CounterItem owner)
                || !ReferenceEquals(item, owner)
                || !state.GeometryByLine.TryGetValue(item.line, out CounterProductGeometry old)
                || !ReferenceEquals(old.Owner, item.product)
                || !(
                    session.Lines[item.line].scanned
                    && state.BagOverflow.Contains(item.line)
                    && !item.product.gameObject.activeInHierarchy
                ) && !CounterProductGeometry.Read(item).SameGeometry(old)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static CounterProductGeometry GetGeometry(RegisterState state, CounterItem item)
    {
        CounterProductGeometry fresh = CounterProductGeometry.Read(item);
        if (
            state.GeometryByLine.TryGetValue(item.line, out CounterProductGeometry cached)
            && fresh.SameGeometry(cached)
        )
        {
            return cached;
        }

        state.GeometryByLine[item.line] = fresh;
        state.ItemsByLine[item.line] = item;
        return fresh;
    }

    private static bool TryGetItemByLine(
        Register register,
        RegisterState state,
        int line,
        out CounterItem? found
    )
    {
        if (state.ItemsByLine.TryGetValue(line, out CounterItem? cached) && cached != null)
        {
            found = cached;
            return true;
        }

        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem candidate = register.items[i];
            if (candidate != null && candidate.product != null && candidate.line == line)
            {
                state.ItemsByLine[line] = candidate;
                found = candidate;
                return true;
            }
        }

        found = null;
        return false;
    }

    private static void CancelMotionPreservingPose(GameObject go, RegisterState? state)
    {
        CancelTrackedMotion(go, state);
        if (go.TryGetComponent(out CounterMove move) && move.enabled)
        {
            move.enabled = false;
        }
    }

    private static void CancelTrackedMotion(GameObject? go, RegisterState? state)
    {
        CancelTrackedPath(go, state);
        CancelTrackedUnderpass(go, state);
    }

    private static void CancelTrackedPath(GameObject? go, RegisterState? state)
    {
        if (
            go != null
            && go.TryGetComponent(out CounterMovePath path)
            && (state is null || state.ActivePaths.Remove(path))
        )
        {
            CounterMovePath.Cancel(path);
        }
    }

    private static void CancelTrackedUnderpass(GameObject? go, RegisterState? state)
    {
        if (
            go != null
            && go.TryGetComponent(out CounterUnderpassMove move)
            && (state is null || state.ActiveUnderpasses.Remove(move))
        )
        {
            CounterUnderpassMove.Cancel(move);
        }
    }

    private static void CancelTrackedPaths(Register register)
    {
        if (!States.TryGetValue(register, out RegisterState state))
        {
            return;
        }

        foreach (CounterMovePath path in state.ActivePaths)
        {
            CounterMovePath.Cancel(path);
        }

        state.ActivePaths.Clear();
        foreach (CounterUnderpassMove move in state.ActiveUnderpasses)
        {
            CounterUnderpassMove.Cancel(move);
        }

        state.ActiveUnderpasses.Clear();
        state.ActiveMotions.Clear();
    }
}
