using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotFloorOverlay
{
    [ThreadStatic]
    private static Snapshot? s_scratch;

    private sealed class Snapshot
    {
        internal readonly List<Collider> Colliders = new(32);
        internal readonly List<Obstacle> Obstacles = new(64);
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct Obstacle(
        int Owner,
        int Collider,
        int Layer,
        Matrix4x4 Pose,
        Bounds Bounds,
        int Revision
    );

    internal static int Refresh(RobotFloorGrid grid, DepthGame depth, string level, int? previous)
    {
        Snapshot snapshot = s_scratch ?? new Snapshot();
        s_scratch = null;
        try
        {
            float floorY = PlanSpace.FloorY(level);
            CollectFixtures(snapshot, depth, level, floorY);
            CollectDoors(snapshot, level, floorY);
            CollectBoxes(snapshot, floorY);
            return Publish(grid, snapshot.Obstacles, level, previous);
        }
        finally
        {
            snapshot.Colliders.Clear();
            snapshot.Obstacles.Clear();
            if (snapshot.Colliders.Capacity <= 512 && snapshot.Obstacles.Capacity <= 2048)
            {
                s_scratch = snapshot;
            }
        }
    }

    internal static int Publish(
        RobotFloorGrid grid,
        List<Obstacle> obstacles,
        string level,
        int? previous
    )
    {
        var hash = new HashCode();
        hash.Add(level, StringComparer.Ordinal);
        hash.Add(ShopNavMesh.Version);
        foreach (Obstacle obstacle in obstacles)
        {
            hash.Add(obstacle);
        }

        int revision = hash.ToHashCode();
        if (previous != revision)
        {
            Stamp(grid, obstacles);
        }

        return revision;
    }

    internal static void Stamp(RobotFloorGrid grid, List<Obstacle> obstacles)
    {
        grid.BeginDynamicOverlay();
        foreach (Obstacle obstacle in obstacles)
        {
            PRect rect = PlanSpace.Rect(obstacle.Bounds);
            grid.MarkObstacleRect(rect.x0, rect.y0, rect.x1, rect.y1);
        }
    }

    private static void CollectFixtures(
        Snapshot snapshot,
        DepthGame depth,
        string level,
        float floorY
    )
    {
        if (depth.fixtures?.all is not { } fixtures)
        {
            return;
        }

        foreach (DepthFixture fixture in fixtures)
        {
            if (
                fixture == null
                || fixture.Hidden
                || !fixture.gameObject.activeInHierarchy
                || !string.Equals(fixture.Level, level, StringComparison.Ordinal)
            )
            {
                continue;
            }

            FurnitureDef? def = fixture.def;
            if (ExcludedFixture(def, level))
            {
                continue;
            }

            int revision = HashCode.Combine(def, fixture.Pose, fixture.unit);
            CollectSolidChildren(snapshot, fixture, floorY, revision);
        }
    }

    internal static bool ExcludedFixture(FurnitureDef? def, string level) =>
        def is not null
        && (
            def.OnCeiling
            || def.IsDecor
            || def.Flat
            || (def.OnWall && PlacementRules.Heights(def, level).bottom > 0.22f)
        );

    private static void CollectDoors(Snapshot snapshot, string level, float floorY)
    {
        for (int i = 0; i < Door.Live.Count; i++)
        {
            Door door = Door.Live[i];
            if (
                door == null
                || !door.gameObject.activeInHierarchy
                || (door.IsOpen && !door.locked && !door.Swinging)
                || !string.Equals(
                    PlanSpace.Level(door.transform.position.y),
                    level,
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            AddCollider(
                snapshot,
                door,
                door.Leaf,
                floorY,
                (door.IsOpen ? 1 : 0) | (door.locked ? 2 : 0) | (door.Swinging ? 4 : 0)
            );
        }
    }

    private static void CollectBoxes(Snapshot snapshot, float floorY)
    {
        for (int i = 0; i < StockBox.Live.Count; i++)
        {
            StockBox box = StockBox.Live[i];
            if (
                box != null
                && box.gameObject.activeInHierarchy
                && !ExcludedLayer(box.gameObject.layer)
                && !box.IsHeld
                && !IsStored(box)
            )
            {
                CollectSolidChildren(snapshot, box, floorY, 0);
            }
        }
    }

    private static bool IsStored(StockBox box) =>
        IsStored(box, box.GetComponentInParent<StorageRack>() != null);

    internal static bool IsStored(StockBox box, bool hasRackParent)
    {
        if (hasRackParent)
        {
            return true;
        }

        foreach (StorageRack rack in StorageRack.All)
        {
            if (rack != null && rack.gameObject.activeInHierarchy && rack.SpotOf(box) != null)
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectSolidChildren(
        Snapshot snapshot,
        Component owner,
        float floorY,
        int revision
    )
    {
        snapshot.Colliders.Clear();
        owner.GetComponentsInChildren(includeInactive: false, snapshot.Colliders);
        foreach (Collider col in snapshot.Colliders)
        {
            AddCollider(snapshot, owner, col, floorY, revision);
        }
    }

    private static void AddCollider(
        Snapshot snapshot,
        Component owner,
        Collider? col,
        float floorY,
        int revision
    )
    {
        if (
            col == null
            || !col.enabled
            || col.isTrigger
            || !col.gameObject.activeInHierarchy
            || ExcludedLayer(col.gameObject.layer)
            || col.GetComponentInParent<ShelfItem>() != null
            || col.GetComponentInParent<Product>() != null
            || col.GetComponentInParent<RobotVac>() != null
            || !ReferenceEquals(col.GetComponentInParent<StockBox>(), owner as StockBox)
        )
        {
            return;
        }

        Bounds bounds = col.bounds;
        if (!Valid(bounds, floorY))
        {
            return;
        }

        snapshot.Obstacles.Add(
            new(
                owner.GetInstanceID(),
                col.GetInstanceID(),
                col.gameObject.layer,
                col.transform.localToWorldMatrix,
                bounds,
                revision
            )
        );
    }

    internal static bool Valid(Bounds bounds, float floorY) =>
        float.IsFinite(bounds.min.x)
        && float.IsFinite(bounds.max.x)
        && float.IsFinite(bounds.min.z)
        && float.IsFinite(bounds.max.z)
        && bounds.size.x > 0f
        && bounds.size.y > 0f
        && bounds.size.z > 0f
        && bounds.min.y <= floorY + 0.22f
        && bounds.max.y >= floorY + 0.02f;

    internal static bool ExcludedLayer(int layer) =>
        layer is HsLayers.Held or HsLayers.Player or HsLayers.Inspect;
}
