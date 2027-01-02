using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class RegisterCounterWidth
{
    private const string BodyName = "FX_RegisterCounter_Body";
    private const float UnitScaleTolerance = 0.001f;
    private const float AxisAlignmentMinimum = 0.99f;

    private static readonly Dictionary<Transform, AppliedUnit> Units = [];
    private static readonly Dictionary<Transform, PendingSlotRestore> PendingRestoredSlots = [];
    private static readonly HashSet<Transform> PendingBagStandUnits = [];
    private static bool s_watchingBagStands;

    internal static ConfigEntry<bool>? Enabled { get; set; }

    internal delegate void CameraPostfix(
        RegisterMode __instance,
        ref float fov,
        bool __runOriginal
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct PositionChange(Transform Part, Vector3 Original, Vector3 Written)
    {
        internal void Restore()
        {
            if (Part != null && Part.localPosition.Equals(Written))
            {
                Part.localPosition = Original;
            }
        }
    }

    private sealed class PendingSlotRestore(
        List<ShelfSlot> slots,
        Dictionary<ShelfSlot, Vector3> previousPositions
    )
    {
        internal List<ShelfSlot> Slots { get; } = slots;
        internal Dictionary<ShelfSlot, Vector3> PreviousPositions { get; } = previousPositions;
    }

    private sealed class AppliedUnit(
        Transform unit,
        Transform body,
        Station mat,
        Vector3 rightWorld,
        Vector3 clerkWorld,
        (float Min, float Max) tabletopRightSpan,
        MeshFilter filter,
        Mesh? originalFilterMesh,
        MeshCollider? collider,
        Mesh? originalColliderMesh,
        RegisterCounterMeshAdapter.MeshLease meshLease,
        List<PositionChange> positions,
        List<ShelfSlot> movedSlots,
        CounterClaim.ClaimLease? claimLease
    )
    {
        internal Transform Unit { get; } = unit;
        internal Transform Body { get; } = body;
        internal Station Mat { get; } = mat;
        internal Vector3 RightWorld { get; } = rightWorld;
        internal Vector3 ClerkWorld { get; } = clerkWorld;
        internal (float Min, float Max) TabletopRightSpan { get; } = tabletopRightSpan;
        internal MeshFilter Filter { get; } = filter;
        internal Mesh? OriginalFilterMesh { get; } = originalFilterMesh;
        internal MeshCollider? Collider { get; } = collider;
        internal Mesh? OriginalColliderMesh { get; } = originalColliderMesh;
        internal RegisterCounterMeshAdapter.MeshLease MeshLease { get; } = meshLease;
        internal List<PositionChange> Positions { get; } = positions;
        internal List<ShelfSlot> MovedSlots { get; } = movedSlots;
        private CounterClaim.ClaimLease? _claimLease = claimLease;

        internal bool HasPositionChange(Transform part)
        {
            for (int i = 0; i < Positions.Count; i++)
            {
                if (ReferenceEquals(Positions[i].Part, part))
                {
                    return true;
                }
            }

            return false;
        }

        internal PendingSlotRestore CapturePendingSlots()
        {
            var previous = new Dictionary<ShelfSlot, Vector3>(MovedSlots.Count);
            for (int i = 0; i < MovedSlots.Count; i++)
            {
                ShelfSlot slot = MovedSlots[i];
                if (slot != null)
                {
                    previous[slot] = slot.transform.position;
                }
            }

            return new PendingSlotRestore(MovedSlots, previous);
        }

        internal void Restore(
            bool deferMeshRetire,
            bool markSlotsDirty,
            bool releaseMeshLease = true
        )
        {
            for (int i = Positions.Count - 1; i >= 0; i--)
            {
                Positions[i].Restore();
            }

            if (Filter != null && ReferenceEquals(Filter.sharedMesh, MeshLease.WidenedMesh))
            {
                Filter.sharedMesh = OriginalFilterMesh;
            }

            if (Collider != null && ReferenceEquals(Collider.sharedMesh, MeshLease.WidenedMesh))
            {
                Collider.sharedMesh = OriginalColliderMesh;
            }

            if (releaseMeshLease)
            {
                RegisterCounterMeshAdapter.Release(MeshLease.Key, deferMeshRetire);
            }

            if (markSlotsDirty)
            {
                MarkSlotsDirty(MovedSlots);
            }

            if (Unit != null)
            {
                CounterSceneReader.InvalidateUnit(Unit);
            }

            _claimLease?.Dispose();
            _claimLease = null;
        }
    }

    internal static void BeforeApply(Transform unit)
    {
        if (unit != null && Units.Remove(unit, out AppliedUnit applied))
        {
            PendingBagStandUnits.Remove(unit);
            PendingRestoredSlots[unit] = applied.CapturePendingSlots();
            applied.Restore(deferMeshRetire: true, markSlotsDirty: false);
        }
    }

    internal static void AfterApply(Transform unit, Station mat, bool __runOriginal)
    {
        if (!__runOriginal || Enabled?.Value != true || unit == null || mat == null)
        {
            FlushPendingSlots(unit);
            RegisterCounterMeshAdapter.PruneUnused();
            return;
        }

        bool applied = false;
        try
        {
            applied = TryApplyToUnit(unit, mat);
        }
        finally
        {
            if (!applied)
            {
                FlushPendingSlots(unit);
                RegisterCounterMeshAdapter.PruneUnused();
            }
        }
    }

    private static bool TryApplyToUnit(Transform unit, Station mat)
    {
        if (
            !TryResolveTargetBody(
                unit,
                mat,
                out Transform? body,
                out Vector3 right,
                out Vector3 clerk
            )
            || !TryResolveBodyAxis(body!, right, out int axisIndex, out int rightAxisSign)
            || !RegisterCounterMeshAdapter.TryAcquireWidenedMesh(
                body!,
                axisIndex,
                rightAxisSign,
                out MeshFilter? filter,
                out MeshCollider? collider,
                out Mesh? originalFilterMesh,
                out Mesh? originalColliderMesh,
                out RegisterCounterMeshAdapter.MeshLease meshLease
            )
        )
        {
            return false;
        }

        return TryCommitLeasedUnit(
            unit,
            body!,
            mat,
            right,
            clerk,
            rightAxisSign,
            filter!,
            originalFilterMesh,
            collider,
            originalColliderMesh,
            meshLease
        );
    }

    private static bool TryCommitLeasedUnit(
        Transform unit,
        Transform body,
        Station mat,
        Vector3 right,
        Vector3 clerk,
        int rightAxisSign,
        MeshFilter filter,
        Mesh? originalFilterMesh,
        MeshCollider? collider,
        Mesh? originalColliderMesh,
        RegisterCounterMeshAdapter.MeshLease meshLease
    )
    {
        bool committed = false;
        CounterClaim.ClaimLease? claim = null;
        try
        {
            (float Min, float Max) tabletopRightSpan = ToRightAxisSpan(
                meshLease.TabletopAxisSpan,
                rightAxisSign
            );
            if (
                !RegisterPeripheralLayout.ValidateClearance(
                    unit,
                    body,
                    mat,
                    right,
                    clerk,
                    tabletopRightSpan
                ) || !CounterClaim.TryAcquire(unit, filter, out claim)
            )
            {
                return false;
            }

            CommitUnit(
                unit,
                body,
                mat,
                right,
                clerk,
                tabletopRightSpan,
                filter,
                originalFilterMesh,
                collider,
                originalColliderMesh,
                meshLease,
                claim
            );
            claim = null;
            committed = true;
            return true;
        }
        finally
        {
            claim?.Dispose();
            if (!committed)
            {
                RegisterCounterMeshAdapter.Release(meshLease.Key, deferRetire: false);
                RegisterCounterMeshAdapter.PruneUnused();
            }
        }
    }

    internal static bool HasWidenedUnits => Units.Count > 0;

    internal static void EnsureBagStandShifted(Transform? unit)
    {
        if (
            Enabled?.Value != true
            || unit == null
            || !Units.TryGetValue(unit, out AppliedUnit? applied)
        )
        {
            return;
        }

        Transform? bagStand = unit.Find(RegisterPeripheralLayout.BagStandName);
        if (bagStand == null)
        {
            return;
        }

        PendingBagStandUnits.Remove(unit);
        if (applied.HasPositionChange(bagStand))
        {
            return;
        }

        if (
            !RegisterPeripheralLayout.CanShiftBagStand(
                unit,
                applied.Body,
                applied.Mat,
                bagStand,
                applied.RightWorld,
                applied.ClerkWorld,
                applied.TabletopRightSpan,
                out float shiftMeters
            )
        )
        {
            return;
        }

        Vector3 delta = unit.InverseTransformVector(applied.RightWorld * shiftMeters);
        Vector3 target = bagStand.localPosition + delta;
        applied.Positions.Add(new PositionChange(bagStand, bagStand.localPosition, target));
        bagStand.localPosition = target;
        Physics.SyncTransforms();
        CounterSceneReader.InvalidateUnit(unit);
    }

    private static void WatchPendingBagStand(Transform unit, AppliedUnit applied)
    {
        if (
            unit.Find(RegisterPeripheralLayout.BagStandName) is { } existing
            && applied.HasPositionChange(existing)
        )
        {
            PendingBagStandUnits.Remove(unit);
            return;
        }

        PendingBagStandUnits.Add(unit);
        if (!s_watchingBagStands)
        {
            s_watchingBagStands = true;
            Application.onBeforeRender += FlushPendingBagStands;
        }
    }

    private static void FlushPendingBagStands()
    {
        if (PendingBagStandUnits.Count == 0)
        {
            StopWatchingBagStands();
            return;
        }

        List<Transform>? done = null;
        foreach (Transform unit in PendingBagStandUnits)
        {
            if (unit == null || !Units.ContainsKey(unit))
            {
                done ??= [];
                done.Add(unit!);
                continue;
            }

            if (unit.Find(RegisterPeripheralLayout.BagStandName) != null)
            {
                done ??= [];
                done.Add(unit);
            }
        }

        if (done is not null)
        {
            for (int i = 0; i < done.Count; i++)
            {
                Transform unit = done[i];
                PendingBagStandUnits.Remove(unit);
                EnsureBagStandShifted(unit);
            }
        }

        if (PendingBagStandUnits.Count == 0)
        {
            StopWatchingBagStands();
        }
    }

    private static void StopWatchingBagStands()
    {
        if (s_watchingBagStands)
        {
            s_watchingBagStands = false;
            Application.onBeforeRender -= FlushPendingBagStands;
        }
    }

    internal static void AfterCamera(RegisterMode __instance, ref float fov, bool __runOriginal)
    {
        if (
            __runOriginal
            && __instance.Reg?.mat != null
            && Units.Count > 0
            && __instance.Reg.mat.transform.parent is { } unit
            && Units.ContainsKey(unit)
        )
        {
            EnsureBagStandShifted(unit);
            if (__instance.Panel is not (RegisterPanel.Change or RegisterPanel.TakeCash))
            {
                fov += 5f;
            }
        }
    }

    internal static void OnSceneUnloaded(Scene scene)
    {
        List<Transform>? obsolete = null;
        foreach (KeyValuePair<Transform, AppliedUnit> pair in Units)
        {
            if (pair.Key == null || pair.Key.gameObject.scene == scene)
            {
                pair.Value.Restore(deferMeshRetire: false, markSlotsDirty: true);
                obsolete ??= [];
                obsolete.Add(pair.Key!);
            }
        }

        if (obsolete is not null)
        {
            for (int i = 0; i < obsolete.Count; i++)
            {
                Units.Remove(obsolete[i]);
                PendingBagStandUnits.Remove(obsolete[i]);
                PendingRestoredSlots.Remove(obsolete[i]);
            }
        }

        if (PendingBagStandUnits.Count == 0)
        {
            StopWatchingBagStands();
        }

        PrunePendingSlotsForScene(scene);
        RegisterCounterMeshAdapter.PruneUnused();
    }

    internal static void RestoreAll()
    {
        foreach (AppliedUnit applied in Units.Values)
        {
            applied.Restore(deferMeshRetire: false, markSlotsDirty: true);
        }

        PendingBagStandUnits.Clear();
        StopWatchingBagStands();
        Units.Clear();
        foreach (PendingSlotRestore pending in PendingRestoredSlots.Values)
        {
            MarkSlotsDirty(pending.Slots);
        }

        PendingRestoredSlots.Clear();
        RegisterCounterMeshAdapter.ClearAll();
        CounterSceneReader.InvalidateAllUnits();
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Partial widening must roll back atomically on any Unity exception."
    )]
    private static void CommitUnit(
        Transform unit,
        Transform body,
        Station mat,
        Vector3 right,
        Vector3 clerk,
        (float Min, float Max) tabletopRightSpan,
        MeshFilter filter,
        Mesh? originalFilterMesh,
        MeshCollider? collider,
        Mesh? originalColliderMesh,
        RegisterCounterMeshAdapter.MeshLease meshLease,
        CounterClaim.ClaimLease? claim
    )
    {
        List<RegisterPeripheralLayout.PlannedMove> planned =
            RegisterPeripheralLayout.PlanDirectChildMoves(
                unit,
                body,
                mat,
                right,
                clerk,
                tabletopRightSpan
            );
        var positions = new List<PositionChange>(planned.Count);
        List<ShelfSlot> movedSlots = RegisterPeripheralLayout.CollectMovedShelfSlots(planned);
        var applied = new AppliedUnit(
            unit,
            body,
            mat,
            right,
            clerk,
            tabletopRightSpan,
            filter,
            originalFilterMesh,
            collider,
            originalColliderMesh,
            meshLease,
            positions,
            movedSlots,
            claim
        );

        try
        {
            filter.sharedMesh = meshLease.WidenedMesh;
            if (collider != null)
            {
                collider.sharedMesh = meshLease.WidenedMesh;
            }

            for (int i = 0; i < planned.Count; i++)
            {
                RegisterPeripheralLayout.PlannedMove move = planned[i];
                positions.Add(
                    new PositionChange(move.Part, move.Part.localPosition, move.TargetLocalPosition)
                );
                move.Part.localPosition = move.TargetLocalPosition;
            }

            Units.Add(unit, applied);
            WatchPendingBagStand(unit, applied);
            PendingRestoredSlots.Remove(unit, out PendingSlotRestore? pending);
            MarkChangedSlotsDirty(movedSlots, pending);
            Physics.SyncTransforms();
            CounterSceneReader.InvalidateUnit(unit);
            RegisterCounterMeshAdapter.PruneUnused();
        }
        catch (Exception)
        {
            Units.Remove(unit);
            applied.Restore(deferMeshRetire: false, markSlotsDirty: false, releaseMeshLease: false);
            throw;
        }
    }

    private static void FlushPendingSlots(Transform? unit)
    {
        if (unit != null && PendingRestoredSlots.Remove(unit, out PendingSlotRestore pending))
        {
            MarkSlotsDirty(pending.Slots);
        }
    }

    private static void PrunePendingSlotsForScene(Scene scene)
    {
        List<Transform>? obsolete = null;
        foreach (KeyValuePair<Transform, PendingSlotRestore> pair in PendingRestoredSlots)
        {
            if (pair.Key == null || pair.Key.gameObject.scene == scene)
            {
                MarkSlotsDirty(pair.Value.Slots);
                obsolete ??= [];
                obsolete.Add(pair.Key!);
            }
        }

        if (obsolete is null)
        {
            return;
        }

        for (int i = 0; i < obsolete.Count; i++)
        {
            PendingRestoredSlots.Remove(obsolete[i]);
        }
    }

    private static void MarkChangedSlotsDirty(
        List<ShelfSlot> movedSlots,
        PendingSlotRestore? pending
    )
    {
        if (pending is null)
        {
            MarkSlotsDirty(movedSlots);
            return;
        }

        var currentSet = new HashSet<ShelfSlot>();
        for (int i = 0; i < movedSlots.Count; i++)
        {
            ShelfSlot slot = movedSlots[i];
            if (slot == null)
            {
                continue;
            }

            currentSet.Add(slot);
            if (
                !pending.PreviousPositions.TryGetValue(slot, out Vector3 previous)
                || !slot.transform.position.Equals(previous)
            )
            {
                StockBatcher.Dirty(slot);
            }
        }

        for (int i = 0; i < pending.Slots.Count; i++)
        {
            ShelfSlot oldSlot = pending.Slots[i];
            if (oldSlot != null && !currentSet.Contains(oldSlot))
            {
                StockBatcher.Dirty(oldSlot);
            }
        }
    }

    private static bool TryResolveTargetBody(
        Transform unit,
        Station mat,
        out Transform? body,
        out Vector3 right,
        out Vector3 clerk
    )
    {
        body = null;
        right = default;
        clerk = default;

        if (
            unit.name.Contains("RegisterSmall", StringComparison.OrdinalIgnoreCase)
            || (mat.transform.parent != null && !ReferenceEquals(mat.transform.parent, unit))
            || HasIncompatibleCustomMoves(RegisterLayout.Current)
        )
        {
            return false;
        }

        body = unit.Find(BodyName);
        if (body == null || !IsUnitScale(body.localScale))
        {
            return false;
        }

        Vector3 forward = mat.Forward;
        right = Vector3.Cross(forward, Vector3.up).normalized;
        clerk = -forward;
        return right.sqrMagnitude >= 0.5f;
    }

    private static bool TryResolveBodyAxis(
        Transform body,
        Vector3 rightWorld,
        out int axisIndex,
        out int rightAxisSign
    )
    {
        Vector3 axis = body.InverseTransformDirection(rightWorld).normalized;
        float ax = Mathf.Abs(axis.x);
        float az = Mathf.Abs(axis.z);
        if (ax >= az && ax >= AxisAlignmentMinimum)
        {
            axisIndex = 0;
            rightAxisSign = axis.x < 0f ? -1 : 1;
            return true;
        }

        if (az > ax && az >= AxisAlignmentMinimum)
        {
            axisIndex = 2;
            rightAxisSign = axis.z < 0f ? -1 : 1;
            return true;
        }

        axisIndex = 0;
        rightAxisSign = 0;
        return false;
    }

    private static (float Min, float Max) ToRightAxisSpan(
        (float Min, float Max) localSpan,
        int rightAxisSign
    ) => rightAxisSign < 0 ? (-localSpan.Max, -localSpan.Min) : (localSpan.Min, localSpan.Max);

    private static bool IsUnitScale(Vector3 scale) =>
        Mathf.Abs(scale.x - 1f) <= UnitScaleTolerance
        && Mathf.Abs(scale.y - 1f) <= UnitScaleTolerance
        && Mathf.Abs(scale.z - 1f) <= UnitScaleTolerance;

    private static bool HasIncompatibleCustomMoves(RegisterLayout? layout)
    {
        if (layout?.moves is not { Length: > 0 } moves)
        {
            return false;
        }

        for (int i = 0; i < moves.Length; i++)
        {
            RegisterLayout.Move move = moves[i];
            if (
                Mathf.Abs(move.yaw) > 0.01f
                || Mathf.Abs(move.lean) > 0.01f
                || move.by.sqrMagnitude > 1e-6f
            )
            {
                return true;
            }
        }

        return false;
    }

    private static void MarkSlotsDirty(List<ShelfSlot> slots)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            ShelfSlot slot = slots[i];
            if (slot != null)
            {
                StockBatcher.Dirty(slot);
            }
        }
    }
}
