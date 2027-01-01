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

    private sealed class ListScratch<T>
    {
        private List<T>? _cached;

        internal ListLease<T> Rent()
        {
            List<T>? list = _cached;
            if (list is not null)
            {
                _cached = null;
                list.Clear();
                return new ListLease<T>(this, list);
            }

            return new ListLease<T>(this, []);
        }

        internal void Return(List<T> list)
        {
            list.Clear();
            _cached ??= list;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct ListLease<T>(ListScratch<T> pool, List<T> value) : IDisposable
    {
        internal List<T> Value { get; } = value;

        public void Dispose() => pool.Return(Value);
    }

    private sealed class SetScratch<T>
    {
        private HashSet<T>? _cached;

        internal SetLease<T> Rent()
        {
            HashSet<T>? set = _cached;
            if (set is not null)
            {
                _cached = null;
                set.Clear();
                return new SetLease<T>(this, set);
            }

            return new SetLease<T>(this, []);
        }

        internal void Return(HashSet<T> set)
        {
            set.Clear();
            _cached ??= set;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct SetLease<T>(SetScratch<T> pool, HashSet<T> value) : IDisposable
    {
        internal HashSet<T> Value { get; } = value;

        public void Dispose() => pool.Return(Value);
    }

    private sealed class RegisterState(BaggingZonePacker packer)
    {
        private readonly SetScratch<int> _seenLines = new();
        private readonly ListScratch<CounterUnderpassMove> _underpassFrame = new();
        private readonly ListScratch<CounterItem> _activeItems = new();
        private readonly ListScratch<(CounterItem Item, CounterPlacement Slot)> _settleCandidates =
            new();
        private readonly ListScratch<CounterItem> _pendingItems = new();
        private readonly ListScratch<CounterItemSpec> _specs = new();
        private readonly ListScratch<CounterItemSpec> _keptSpecs = new();
        private readonly ListScratch<CounterPlacement> _keptPlacements = new();
        private readonly ListScratch<CounterPlacement> _obstacles = new();
        private readonly ListScratch<CounterPlacement> _unscanned = new();
        private readonly ListScratch<CounterPlacement> _scanned = new();
        private readonly ListScratch<CounterPlacement> _liftedBefore = new();
        private readonly SetScratch<int> _liftedLines = new();
        private readonly SetScratch<int> _displacedLines = new();
        private readonly ListScratch<int> _pruneKeys = new();

        internal BaggingZonePacker Packer { get; } = packer;
        internal BaggingZonePacker ScanPacker { get; } = new(packer.Surface);
        internal CounterSurface Surface => Packer.Surface;
        internal Dictionary<int, CounterPlacement> Unscanned { get; } = [];
        internal Dictionary<int, CounterPlacement> Scanned { get; } = [];
        internal Dictionary<int, CounterPlacement> ScannedAtCounter { get; } = [];
        internal CounterScanBudget? ScanBudget { get; set; }
        internal int LastScanEvaluations { get; set; }
        internal ScanReflowPlan? PreparedScan { get; set; }
        internal int ScanRevision { get; set; }
        internal int PackerRevision { get; set; }
        internal CheckoutSession? Session { get; set; }
        internal Dictionary<int, CounterItem> ItemsByLine { get; } = [];
        internal Dictionary<int, CheckoutLine> LinesByIndex { get; } = [];
        internal Dictionary<int, CheckoutPose> OriginalPoses { get; } = [];
        internal Dictionary<int, CounterProductGeometry> GeometryByLine { get; } = [];
        internal Dictionary<int, ActiveMotion> ActiveMotions { get; } = [];
        internal HashSet<CounterMovePath> ActivePaths { get; } = [];
        internal HashSet<int> BagOverflow { get; } = [];
        internal HashSet<CounterUnderpassMove> ActiveUnderpasses { get; } = [];
        internal int LastUnderpassFrame { get; set; } = -1;

        internal SetLease<int> RentSeenLines() => _seenLines.Rent();

        internal ListLease<CounterUnderpassMove> RentUnderpassFrame() => _underpassFrame.Rent();

        internal ListLease<CounterItem> RentActiveItems() => _activeItems.Rent();

        internal ListLease<(CounterItem Item, CounterPlacement Slot)> RentSettleCandidates() =>
            _settleCandidates.Rent();

        internal ListLease<CounterItem> RentPendingItems() => _pendingItems.Rent();

        internal ListLease<CounterItemSpec> RentSpecs() => _specs.Rent();

        internal ListLease<CounterItemSpec> RentKeptSpecs() => _keptSpecs.Rent();

        internal ListLease<CounterPlacement> RentKeptPlacements() => _keptPlacements.Rent();

        internal ListLease<CounterPlacement> RentObstacles() => _obstacles.Rent();

        internal ListLease<CounterPlacement> RentUnscanned() => _unscanned.Rent();

        internal ListLease<CounterPlacement> RentScanned() => _scanned.Rent();

        internal ListLease<CounterPlacement> RentLiftedBefore() => _liftedBefore.Rent();

        internal SetLease<int> RentLiftedLines() => _liftedLines.Rent();

        internal SetLease<int> RentDisplacedLines() => _displacedLines.Rent();

        internal ListLease<int> RentPruneKeys() => _pruneKeys.Rent();
    }

    private static bool IsStateOwned(Register register, RegisterState state) =>
        States.TryGetValue(register, out RegisterState current) && ReferenceEquals(state, current);

    private static int CommitPackerSnapshot(RegisterState state, BaggingPackerSnapshot snapshot)
    {
        state.Packer.RestoreSnapshot(snapshot);
        return ++state.PackerRevision;
    }

    private static void ReconcileMoveAfterGo(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterMove? move,
        (Vector3 Position, Quaternion Rotation) targetPose,
        (Vector3 Position, Quaternion Rotation) origin,
        int revision
    )
    {
        if (
            IsStateOwned(register, state)
            && (state.ScanRevision == revision || IsMoveCurrentForItem(item, move, targetPose))
        )
        {
            TrackMotion(state, item, move, origin);
            return;
        }

        if (
            move != null
            && move.enabled
            && move.to.Equals(targetPose.Position)
            && move.r1.Equals(targetPose.Rotation)
            && (
                !item.restPos.Equals(targetPose.Position)
                || !item.restRot.Equals(targetPose.Rotation)
            )
        )
        {
            RestoreSupersededMove(register, state, item, move);
        }
    }

    private static void RestoreSupersededMove(
        Register register,
        RegisterState state,
        CounterItem item,
        CounterMove move
    )
    {
        if (!IsStateOwned(register, state))
        {
            move.enabled = false;
            CounterMoveAdapter.ClearDelayedLaunch(move);
            return;
        }

        if (
            item.gameObject.TryGetComponent(out CounterUnderpassMove track)
            && state.ActiveUnderpasses.Contains(track)
            && track.enabled
        )
        {
            move.enabled = false;
            CounterMoveAdapter.ClearDelayedLaunch(move);
            track.ResyncLegacyAfterSupersededGo();
            return;
        }

        if (
            state.OriginalPoses.TryGetValue(item.line, out CheckoutPose pose)
            && ReferenceEquals(pose.Motion.Move, move)
            && RestoreTrackedCounterMove(state, item, pose, move)
        )
        {
            return;
        }

        move.enabled = false;
        CounterMoveAdapter.ClearDelayedLaunch(move);
    }

    private static bool RestoreTrackedCounterMove(
        RegisterState state,
        CounterItem item,
        CheckoutPose pose,
        CounterMove move
    )
    {
        if (!state.ActiveMotions.ContainsKey(item.line))
        {
            return false;
        }

        bool hasPath =
            item.gameObject.TryGetComponent(out CounterMovePath path)
            && state.ActivePaths.Contains(path)
            && path.enabled;
        bool matchesRest =
            pose.Motion.Target.Equals(item.restPos) && pose.Motion.Rotation.Equals(item.restRot);
        if (!hasPath && !matchesRest)
        {
            return false;
        }

        move.to = pose.Motion.Target;
        move.r1 = pose.Motion.Rotation;
        move.dur = pose.Motion.Duration;
        move.delay = pose.MotionDelay;
        move.lift = pose.Motion.Lift;
        move.t = 0f;
        move.started = false;
        move.enabled = true;
        if (hasPath)
        {
            path.ResyncFirstMove(move);
        }

        TrackMotion(state, item, move, pose.WrittenActual);
        return true;
    }

    private static bool IsMoveCurrentForItem(
        CounterItem item,
        CounterMove? move,
        (Vector3 Position, Quaternion Rotation) targetPose
    ) =>
        item.restPos.Equals(targetPose.Position)
        && item.restRot.Equals(targetPose.Rotation)
        && (
            move == null
            || (
                ReferenceEquals(item.gameObject.GetComponent<CounterMove>(), move)
                && move.to.Equals(targetPose.Position)
                && move.r1.Equals(targetPose.Rotation)
            )
        );

    internal sealed class ScanValidation
    {
        internal object? State { get; set; }
        internal Dictionary<int, ScanPose> Poses { get; } = [];
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct ScanPose(
        (Vector3 Position, Quaternion Rotation) Actual,
        (Vector3 Position, Quaternion Rotation) Rest,
        MotionIdentity Motion
    );

    private static ScanPose ObserveScanPose(CounterItem item) =>
        new(ActualPose(item.transform), (item.restPos, item.restRot), CaptureMotion(item));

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
        internal float MotionDelay { get; set; }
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
            || !ValidateScan(register, state, item)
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
            CounterGoodsLayoutModule.InvalidateScanValidation();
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
            pose.MotionDelay = move != null ? move.delay : 0f;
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
        using var tracksLease = state.RentUnderpassFrame();
        List<CounterUnderpassMove> tracks = tracksLease.Value;
        tracks.AddRange(state.ActiveUnderpasses);
        foreach (CounterUnderpassMove motion in tracks)
        {
            if (motion != null && motion.enabled)
            {
                motion.AdvanceTrack(dt);
            }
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

    private static bool ValidateScan(Register register, RegisterState state, CounterItem item)
    {
        ScanValidation? validation = CounterGoodsLayoutModule.ValidationFor(register, item);
        if (!CheckBasketIdentity(register, state))
        {
            return false;
        }

        if (
            validation is not null
            && ReferenceEquals(validation.State, state)
            && ScanPosesMatch(register, item, validation)
        )
        {
            return true;
        }

        if (!CheckBasketGeometry(register, state))
        {
            return false;
        }

        if (validation is not null)
        {
            validation.State = state;
            validation.Poses.Clear();
            foreach (CounterItem member in register.items)
            {
                validation.Poses[member.line] = ObserveScanPose(member);
            }
        }

        return true;
    }

    private static bool ScanPosesMatch(
        Register register,
        CounterItem scanned,
        ScanValidation validation
    )
    {
        foreach (CounterItem item in register.items)
        {
            if (!validation.Poses.TryGetValue(item.line, out ScanPose expected))
            {
                return false;
            }

            ScanPose observed = ObserveScanPose(item);
            if (
                expected.Actual != observed.Actual
                || expected.Rest != observed.Rest
                || (!ReferenceEquals(item, scanned) && !expected.Motion.Matches(observed.Motion))
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool CheckBasketStillOwned(Register register, RegisterState state) =>
        CheckBasketIdentity(register, state) && CheckBasketGeometry(register, state);

    private static bool CheckBasketIdentity(Register register, RegisterState state)
    {
        CheckoutSession session = register.Session;
        if (
            session is null
            || !ReferenceEquals(session, state.Session)
            || register.items.Count != state.ItemsByLine.Count
            || session.Lines.Count != state.LinesByIndex.Count
        )
        {
            return false;
        }

        using var seenLease = state.RentSeenLines();
        HashSet<int> seenLines = seenLease.Value;
        foreach (CounterItem item in register.items)
        {
            if (
                !IsBasketLine(register, item, session)
                || !seenLines.Add(item.line)
                || !state.LinesByIndex.TryGetValue(item.line, out CheckoutLine line)
                || !ReferenceEquals(session.Lines[item.line], line)
                || !state.ItemsByLine.TryGetValue(item.line, out CounterItem owner)
                || !ReferenceEquals(item, owner)
                || !state.GeometryByLine.TryGetValue(item.line, out CounterProductGeometry old)
                || !ReferenceEquals(old.Owner, item.product)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool CheckBasketGeometry(Register register, RegisterState state)
    {
        CounterSurface? scene = CounterSceneReader.Read(register);
        if (
            scene is null
            || (
                !ReferenceEquals(scene, state.Surface)
                && (
                    scene.SupportBounds != state.Surface.SupportBounds
                    || scene.GoodsAnchor != state.Surface.GoodsAnchor
                    || scene.BaggingAnchor != state.Surface.BaggingAnchor
                    || !scene.Obstacles.SequenceEqual(state.Surface.Obstacles)
                )
            )
        )
        {
            return false;
        }

        foreach (CounterItem item in register.items)
        {
            if (
                state.LinesByIndex[item.line].scanned
                && state.BagOverflow.Contains(item.line)
                && !item.product.gameObject.activeInHierarchy
            )
            {
                continue;
            }

            if (!CounterProductGeometry.Read(item).SameGeometry(state.GeometryByLine[item.line]))
            {
                return false;
            }
        }

        return true;
    }

    private static CounterProductGeometry GetGeometry(RegisterState state, CounterItem item)
    {
        if (
            state.GeometryByLine.TryGetValue(item.line, out CounterProductGeometry cached)
            && ReferenceEquals(cached.Owner, item.product)
        )
        {
            return cached;
        }

        CounterProductGeometry fresh = CounterProductGeometry.Read(item);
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
