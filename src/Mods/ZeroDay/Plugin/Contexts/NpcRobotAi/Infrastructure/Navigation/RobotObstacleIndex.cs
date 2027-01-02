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

internal sealed class RobotObstacleIndex
{
    private readonly Dictionary<Component, Entry> _entries = new();
    private readonly HashSet<Component> _dirtyOwners = new();
    private readonly HashSet<Component> _forceRecollectOwners = new();
    private readonly List<Entry> _ordered = new(96);
    private readonly List<Entry> _next = new(96);
    private readonly List<Collider> _colliders = new(32);
    private readonly RackSpots _racks = new();
    private DepthGame? _depth;
    private int _frame = -1;
    private int _navVersion = -1;
    private bool _dirty = true;
    private bool _recollectAll;
    private bool _forceRecollectAll;

    internal int Version { get; private set; }

    internal int CollectionCount { get; private set; }

    internal void MarkDirty(Component? owner, bool recollect)
    {
        _dirty = true;
        if (owner == null)
        {
            _recollectAll = true;
            _forceRecollectAll |= recollect;
            return;
        }

        _dirtyOwners.Add(owner);
        if (recollect)
        {
            _forceRecollectOwners.Add(owner);
        }
    }

    internal void Reset()
    {
        _entries.Clear();
        _dirtyOwners.Clear();
        _forceRecollectOwners.Clear();
        _ordered.Clear();
        _next.Clear();
        _racks.Clear();
        _depth = null;
        _dirty = true;
        _recollectAll = false;
        _forceRecollectAll = false;
        Version++;
    }

    internal void Verify(DepthGame depth, int frame, bool force = false)
    {
        int navVersion = ShopNavMesh.Version;
        if (!ReferenceEquals(_depth, depth))
        {
            Reset();
            _depth = depth;
        }

        if (!force && !_dirty && _frame == frame && _navVersion == navVersion)
        {
            return;
        }

        _racks.Verify();
        bool changed = ReadOwners(depth, force) || _navVersion != navVersion;
        _dirtyOwners.Clear();
        _forceRecollectOwners.Clear();
        _dirty = false;
        _recollectAll = false;
        _forceRecollectAll = false;
        ObstacleEvents.MarkClean();
        _navVersion = navVersion;
        _frame = frame;
        if (changed)
        {
            Version++;
        }
    }

    private bool ReadOwners(DepthGame depth, bool checkColliders)
    {
        bool changed = false;
        _next.Clear();
        if (depth.fixtures?.all is { } fixtures)
        {
            foreach (DepthFixture fixture in fixtures)
            {
                changed |= ReadOwner(depth, fixture, checkColliders);
            }
        }

        foreach (Door door in Door.Live)
        {
            changed |= ReadOwner(depth, door, checkColliders);
        }

        foreach (StockBox box in StockBox.Live)
        {
            changed |= ReadOwner(depth, box, checkColliders);
        }

        for (int i = 0; i < _ordered.Count; i++)
        {
            Entry entry = _ordered[i];
            if (!entry.Seen)
            {
                _entries.Remove(entry.Owner);
            }

            changed |= i >= _next.Count || !ReferenceEquals(entry, _next[i]);
        }

        _ordered.Clear();
        foreach (Entry entry in _next)
        {
            entry.Seen = false;
            _ordered.Add(entry);
        }
        _next.Clear();

        return changed;
    }

    private bool ReadOwner(DepthGame depth, Component owner, bool checkColliders)
    {
        if (owner == null)
        {
            return false;
        }

        bool added = !_entries.TryGetValue(owner, out Entry? entry);
        if (entry == null)
        {
            entry = new Entry(owner);
            _entries.Add(owner, entry);
        }

        entry.Seen = true;
        _next.Add(entry);
        bool changed = entry.Verify(
            this,
            depth,
            _recollectAll || _dirtyOwners.Contains(owner),
            _forceRecollectAll || _forceRecollectOwners.Contains(owner),
            checkColliders
        );
        if (changed)
        {
            entry.Version++;
        }

        return added || changed;
    }

    private bool Collect(Entry entry, bool onlyIfChanged = false)
    {
        _colliders.Clear();
        if (entry.Owner is Door door)
        {
            if (door.Leaf is { } leaf && leaf != null)
            {
                _colliders.Add(leaf);
            }
        }
        else
        {
            entry.Owner.GetComponentsInChildren(includeInactive: true, _colliders);
        }

        if (onlyIfChanged && entry.MatchesColliders(_colliders))
        {
            _colliders.Clear();
            return false;
        }

        CollectionCount++;
        entry.Rebuild(_colliders);
        _colliders.Clear();
        return true;
    }

    internal sealed class Publication
    {
        private List<IndexedObstacle> _published = new(64);
        private List<IndexedObstacle> _candidate = new(64);
        private readonly List<RobotFloorOverlay.Obstacle> _rectangles = new(64);
        private readonly Dictionary<Entry, OwnerSnapshot> _publishedOwners = new();
        private readonly List<Entry> _dirtyOwners = new(16);
        private int _verifiedVersion = -1;
        private int _navVersion = -1;
        private int _referenceFrame = -1;
        private int? _referenceRevision;

        internal void RefreshReference(
            RobotFloorGrid grid,
            DepthGame depth,
            string level,
            int frame,
            bool force
        )
        {
            if (force || _referenceFrame != frame)
            {
                _referenceRevision = RobotFloorOverlay.Refresh(
                    grid,
                    depth,
                    level,
                    _referenceRevision
                );
                _referenceFrame = frame;
                ObstacleEvents.MarkClean();
            }
        }

        internal void Refresh(
            RobotObstacleIndex index,
            RobotFloorGrid grid,
            string level,
            bool force
        )
        {
            if (!force && _verifiedVersion == index.Version)
            {
                return;
            }

            UpdateOwners(index, level);
            _candidate.Clear();
            foreach (Entry entry in index._ordered)
            {
                _candidate.AddRange(_publishedOwners[entry].Obstacles);
            }

            if (force || _navVersion != index._navVersion || !SameObstacles())
            {
                _rectangles.Clear();
                foreach (IndexedObstacle obstacle in _candidate)
                {
                    _rectangles.Add(obstacle.Rect);
                }

                RobotFloorOverlay.Stamp(grid, _rectangles);
                (_published, _candidate) = (_candidate, _published);
                _navVersion = index._navVersion;
            }

            _verifiedVersion = index.Version;
        }

        private void UpdateOwners(RobotObstacleIndex index, string level)
        {
            _dirtyOwners.Clear();
            foreach (Entry entry in index._ordered)
            {
                if (!_publishedOwners.TryGetValue(entry, out OwnerSnapshot? snapshot))
                {
                    snapshot = new OwnerSnapshot();
                    _publishedOwners.Add(entry, snapshot);
                }

                if (snapshot.Version != entry.Version)
                {
                    _dirtyOwners.Add(entry);
                }

                snapshot.LastSeen = index.Version;
            }

            float floorY = PlanSpace.FloorY(level);
            foreach (Entry entry in _dirtyOwners)
            {
                OwnerSnapshot snapshot = _publishedOwners[entry];
                snapshot.Obstacles.Clear();
                entry.AppendTo(snapshot.Obstacles, level, floorY);
                snapshot.Version = entry.Version;
            }

            _dirtyOwners.Clear();
            foreach (KeyValuePair<Entry, OwnerSnapshot> pair in _publishedOwners)
            {
                if (pair.Value.LastSeen != index.Version)
                {
                    _dirtyOwners.Add(pair.Key);
                }
            }

            foreach (Entry entry in _dirtyOwners)
            {
                _publishedOwners.Remove(entry);
            }

            _dirtyOwners.Clear();
        }

        private sealed class OwnerSnapshot
        {
            internal int Version { get; set; } = -1;
            internal int LastSeen { get; set; }
            internal List<IndexedObstacle> Obstacles { get; } = new(4);
        }

        private bool SameObstacles()
        {
            if (_published.Count != _candidate.Count)
            {
                return false;
            }

            for (int i = 0; i < _published.Count; i++)
            {
                if (_published[i] != _candidate[i])
                {
                    return false;
                }
            }

            return true;
        }
    }

    private sealed class Entry(Component owner)
    {
        private readonly List<Node> _nodes = new(16);
        private readonly List<ColliderEntry> _solids = new(8);
        private OwnerPose _pose;
        private bool _collected;
        private bool _rackParent;
        private bool _rackKnown;
        private bool _stored;
        private int _rackVersion = -1;
        private bool _unknownFixture;
        private bool _eligible;
        private bool _needsRecollect;

        internal Component Owner { get; } = owner;
        internal bool Seen { get; set; }
        internal int Version { get; set; }

        internal bool Verify(
            RobotObstacleIndex index,
            DepthGame depth,
            bool dirty,
            bool forceRecollect,
            bool checkColliders
        )
        {
            OwnerPose pose = ReadPose();
            bool poseChanged = pose != _pose;
            bool replaced =
                !ReferenceEquals(_pose.Unit, pose.Unit) || !ReferenceEquals(_pose.Def, pose.Def);
            bool treeChanged = !_collected || replaced || !TreeMatches();
            if (dirty)
            {
                _needsRecollect = true;
            }

            if (Owner is DepthFixture fixture && (!_collected || replaced))
            {
                _unknownFixture =
                    !fixture.original
                    && pose.Def is { IsStorage: false } def
                    && depth.config?.Prefab(def.unit) == null;
            }

            bool recollect =
                treeChanged
                || (_needsRecollect && (pose.Active || forceRecollect))
                || (_unknownFixture && pose.Active);
            bool recollected = false;
            if (recollect)
            {
                _needsRecollect = false;
                recollected = index.Collect(this);
            }
            else if (checkColliders && pose.Active)
            {
                recollected = index.Collect(this, onlyIfChanged: true);
            }

            if (recollected && Owner is Door door)
            {
                pose = pose with { Unit = door.leaf };
            }

            bool eligible =
                pose.Active && Eligible(index, pose, poseChanged || dirty || treeChanged);
            _pose = pose;
            bool changed = poseChanged || eligible != _eligible || recollected;
            _eligible = eligible;
            if (eligible)
            {
                foreach (ColliderEntry collider in _solids)
                {
                    changed |= collider.Verify();
                }
            }

            return changed;
        }

        internal bool MatchesColliders(List<Collider> colliders)
        {
            int solidIndex = 0;
            for (int i = 0; i < colliders.Count; i++)
            {
                Collider collider = colliders[i];
                if (collider == null)
                {
                    continue;
                }

                if (
                    solidIndex >= _solids.Count
                    || !ReferenceEquals(_solids[solidIndex].Collider, collider)
                )
                {
                    return false;
                }

                solidIndex++;
            }

            return solidIndex == _solids.Count;
        }

        private OwnerPose ReadPose()
        {
            Transform root = Owner.transform;
            bool active = Owner.gameObject.activeInHierarchy;
            return Owner switch
            {
                DepthFixture fixture => new(
                    active && !fixture.Hidden,
                    fixture.Level,
                    fixture.def,
                    fixture.unit,
                    fixture.Pose,
                    root.parent,
                    root.position,
                    0
                ),
                Door door => new(
                    active,
                    PlanSpace.Level(root.position.y),
                    null,
                    door.leaf,
                    default,
                    root.parent,
                    root.position,
                    (door.IsOpen ? 1 : 0) | (door.locked ? 2 : 0) | (door.Swinging ? 4 : 0)
                ),
                StockBox box => new(
                    active,
                    null,
                    null,
                    null,
                    default,
                    root.parent,
                    root.position,
                    box.IsHeld || RobotFloorOverlay.ExcludedLayer(box.gameObject.layer) ? 1 : 0
                ),
                _ => default,
            };
        }

        private bool Eligible(RobotObstacleIndex index, OwnerPose pose, bool ownerChanged)
        {
            if (Owner is DepthFixture)
            {
                return !RobotFloorOverlay.ExcludedFixture(pose.Def, pose.Level!);
            }

            if (Owner is Door)
            {
                return pose.Flags != 1;
            }

            if (pose.Flags != 0)
            {
                return false;
            }

            if (ownerChanged || !_rackKnown || _rackVersion != index._racks.Version)
            {
                _stored = RobotFloorOverlay.IsStored((StockBox)Owner, _rackParent);
                _rackKnown = true;
                _rackVersion = index._racks.Version;
            }

            return !_stored;
        }

        private bool TreeMatches()
        {
            foreach (Node node in _nodes)
            {
                if (!node.Matches())
                {
                    return false;
                }
            }

            foreach (ColliderEntry collider in _solids)
            {
                if (collider.Collider == null)
                {
                    return false;
                }
            }

            return true;
        }

        internal void Rebuild(List<Collider> colliders)
        {
            _nodes.Clear();
            _solids.Clear();
            Transform root = Owner.transform;
            CollectTree(root);

            for (Transform parent = root.parent; parent != null; parent = parent.parent)
            {
                _nodes.Add(new Node(parent, parent.parent, -1));
            }

            foreach (Collider collider in colliders)
            {
                if (collider != null)
                {
                    _solids.Add(new ColliderEntry(collider, Owner));
                    if (Owner is Door)
                    {
                        AddDoorLeafParents(collider.transform, root);
                    }
                }
            }

            _rackParent =
                Owner is StockBox && Owner.GetComponentInParent<StorageRack>(true) != null;
            _collected = true;
        }

        private void AddDoorLeafParents(Transform leaf, Transform root)
        {
            for (
                Transform node = leaf;
                node != null && !ReferenceEquals(node, root);
                node = node.parent
            )
            {
                _nodes.Add(new Node(node, node.parent, -1));
            }
        }

        private void CollectTree(Transform root)
        {
            int count = root.childCount;
            _nodes.Add(new Node(root, root.parent, count));
            for (int i = 0; i < count; i++)
            {
                CollectTree(root.GetChild(i));
            }
        }

        internal void AppendTo(List<IndexedObstacle> result, string level, float floorY)
        {
            if (
                !_eligible
                || (
                    _pose.Level != null
                    && !string.Equals(_pose.Level, level, StringComparison.Ordinal)
                )
            )
            {
                return;
            }

            foreach (ColliderEntry collider in _solids)
            {
                ColliderPose signature = collider.Pose;
                if (signature.Usable && RobotFloorOverlay.Valid(signature.Bounds, floorY))
                {
                    result.Add(
                        new IndexedObstacle(
                            new RobotFloorOverlay.Obstacle(
                                Owner.GetInstanceID(),
                                collider.Collider.GetInstanceID(),
                                signature.Layer,
                                signature.Matrix,
                                signature.Bounds,
                                _pose.Flags
                            ),
                            _pose,
                            signature.Shape
                        )
                    );
                }
            }
        }
    }

    private sealed class ColliderEntry(Collider collider, Component owner)
    {
        private readonly bool _excluded =
            collider.GetComponentInParent<ShelfItem>(true) != null
            || collider.GetComponentInParent<Product>(true) != null
            || collider.GetComponentInParent<RobotVac>(true) != null
            || !ReferenceEquals(collider.GetComponentInParent<StockBox>(true), owner as StockBox);

        internal Collider Collider { get; } = collider;
        internal ColliderPose Pose { get; private set; }

        internal bool Verify()
        {
            int layer = Collider.gameObject.layer;
            bool enabled = Collider.enabled;
            bool trigger = Collider.isTrigger;
            bool active = Collider.gameObject.activeInHierarchy;
            bool usable =
                !_excluded
                && enabled
                && !trigger
                && active
                && !RobotFloorOverlay.ExcludedLayer(layer);
            ColliderPose next = usable
                ? new ColliderPose(
                    true,
                    enabled,
                    trigger,
                    active,
                    layer,
                    Collider.transform.localToWorldMatrix,
                    Collider.bounds,
                    ReadShape(Collider)
                )
                : new ColliderPose(
                    false,
                    enabled,
                    trigger,
                    active,
                    layer,
                    default,
                    default,
                    default
                );
            bool changed = next != Pose;
            Pose = next;
            return changed;
        }

        private static ColliderShape ReadShape(Collider collider) =>
            collider switch
            {
                BoxCollider box => new(box.center, box.size, null),
                SphereCollider sphere => new(sphere.center, new Vector3(sphere.radius, 0, 0), null),
                CapsuleCollider capsule => new(
                    capsule.center,
                    new Vector3(capsule.radius, capsule.height, capsule.direction),
                    null
                ),
                MeshCollider mesh => new(
                    Vector3.zero,
                    new Vector3(mesh.convex ? 1 : 0, (int)mesh.cookingOptions, 0),
                    mesh.sharedMesh
                ),
                _ => default,
            };
    }

    private sealed class RackSpots
    {
        private readonly List<RackSpot> _verified = new(48);
        private readonly List<RackSpot> _current = new(48);

        internal int Version { get; private set; }

        internal void Clear()
        {
            _verified.Clear();
            _current.Clear();
            Version++;
        }

        internal void Verify()
        {
            _current.Clear();
            foreach (StorageRack rack in StorageRack.All)
            {
                if (rack == null || !rack.gameObject.activeInHierarchy)
                {
                    continue;
                }

                foreach (Transform spot in rack.spots)
                {
                    if (spot != null)
                    {
                        _current.Add(new RackSpot(rack, spot, spot.localToWorldMatrix));
                    }
                }
            }

            if (_current.Count != _verified.Count || !Matches())
            {
                _verified.Clear();
                _verified.AddRange(_current);
                Version++;
            }
        }

        private bool Matches()
        {
            for (int i = 0; i < _current.Count; i++)
            {
                if (_current[i] != _verified[i])
                {
                    return false;
                }
            }

            return true;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct RackSpot(
        StorageRack Rack,
        Transform Transform,
        Matrix4x4 Matrix
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Node(Transform Transform, Transform? Parent, int ChildCount)
    {
        internal bool Matches() =>
            Transform != null
            && ReferenceEquals(Parent, Transform.parent)
            && (ChildCount < 0 || ChildCount == Transform.childCount);
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct ColliderShape(Vector3 Center, Vector3 Size, Mesh? Mesh);

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct OwnerPose(
        bool Active,
        string? Level,
        FurnitureDef? Def,
        UnityEngine.Object? Unit,
        PlanPose Pose,
        Transform? Parent,
        Vector3 Position,
        int Flags
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct ColliderPose(
        bool Usable,
        bool Enabled,
        bool Trigger,
        bool Active,
        int Layer,
        Matrix4x4 Matrix,
        Bounds Bounds,
        ColliderShape Shape
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct IndexedObstacle(
        RobotFloorOverlay.Obstacle Rect,
        OwnerPose Owner,
        ColliderShape Shape
    );
}
