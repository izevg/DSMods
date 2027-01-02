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
    private const int AmortizedSweepCadenceFrames = 15;
    private const int AmortizedSweepBatchSize = 4;

    private readonly Dictionary<Component, Entry> _entries = new();
    private readonly HashSet<Component> _dirtyOwners = new();
    private readonly HashSet<Component> _forceRecollectOwners = new();
    private readonly List<Entry> _ordered = new(96);
    private readonly List<Entry> _next = new(96);
    private readonly List<Collider> _colliders = new(32);
    private readonly List<Collider> _nodeColliders = new(8);
    private readonly RackSpots _racks = new();
    private DepthGame? _depth;
    private int _frame = -1;
    private int _lastSweepFrame = -1;
    private int _sweepCursor;
    private int _navVersion = -1;
    private int _fixtureCount = -1;
    private int _doorCount = -1;
    private int _boxCount = -1;
    private bool _dirty = true;
    private bool _recollectAll;
    private bool _forceRecollectAll;

    internal int Version { get; private set; }

    internal int CollectionCount { get; private set; }

    internal int ColliderVerifyCount { get; private set; }

    internal int HierarchyWalkCount { get; private set; }

    internal int StaticFixtureVisitCount { get; private set; }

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
        _frame = -1;
        _lastSweepFrame = -1;
        _sweepCursor = 0;
        _fixtureCount = -1;
        _doorCount = -1;
        _boxCount = -1;
        _dirty = true;
        _recollectAll = false;
        _forceRecollectAll = false;
        Version++;
    }

    internal void Verify(
        DepthGame depth,
        int frame,
        bool force = false,
        bool refreshDynamic = false
    )
    {
        int navVersion = ShopNavMesh.Version;
        if (!ReferenceEquals(_depth, depth))
        {
            Reset();
            _depth = depth;
        }

        if (!force && !refreshDynamic && !_dirty && _frame == frame && _navVersion == navVersion)
        {
            return;
        }

        bool navChanged = _navVersion != navVersion;
        bool initialScan = _lastSweepFrame < 0;
        bool fullScan =
            force || navChanged || initialScan || _recollectAll || OwnerCountsChanged(depth);
        bool changed = navChanged;
        if (fullScan)
        {
            _racks.Verify();
            bool checkColliders = force || navChanged || initialScan || _recollectAll;
            changed |= ReadOwners(depth, checkColliders, verifyStaticColliders: checkColliders);
            _sweepCursor = 0;
            _lastSweepFrame = frame;
        }
        else
        {
            if (_racks.HasStructuralChange())
            {
                _racks.Verify();
            }

            changed |= VerifyDynamicAndLocalDirtyOwners(depth);
            if (frame < _lastSweepFrame || frame - _lastSweepFrame >= AmortizedSweepCadenceFrames)
            {
                _lastSweepFrame = frame;
                changed |= VerifyAmortizedStaticSlice(depth);
            }
        }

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

    private bool VerifyAmortizedStaticSlice(DepthGame depth)
    {
        if (depth.fixtures?.all is not { Count: > 0 } fixtures)
        {
            return false;
        }

        if (_sweepCursor >= fixtures.Count)
        {
            _sweepCursor = 0;
        }

        bool changed = false;
        int budget = Math.Min(AmortizedSweepBatchSize, fixtures.Count);
        for (int i = 0; i < budget; i++)
        {
            DepthFixture fixture = fixtures[_sweepCursor];
            _sweepCursor = (_sweepCursor + 1) % fixtures.Count;
            if (fixture == null || _dirtyOwners.Contains(fixture))
            {
                continue;
            }

            if (!_entries.TryGetValue(fixture, out Entry? entry))
            {
                _racks.Verify();
                _sweepCursor = 0;
                return ReadOwners(depth, checkColliders: true, verifyStaticColliders: true)
                    || changed;
            }

            StaticFixtureVisitCount++;
            if (
                entry.Verify(
                    this,
                    depth,
                    specificDirty: false,
                    globalDirty: false,
                    forceRecollect: false,
                    checkColliders: true,
                    verifyStaticColliders: true
                )
            )
            {
                entry.Version++;
                changed = true;
            }
        }

        return changed;
    }

    private bool OwnerCountsChanged(DepthGame depth)
    {
        int fixtures = depth.fixtures?.all?.Count ?? 0;
        return fixtures != _fixtureCount
            || Door.Live.Count != _doorCount
            || StockBox.Live.Count != _boxCount;
    }

    private bool VerifyDynamicAndLocalDirtyOwners(DepthGame depth)
    {
        bool changed = false;
        if (
            !TryVerifySpecificDirtyOwners(depth, ref changed)
            || !TryVerifyDynamicList(depth, Door.Live, ref changed)
            || !TryVerifyDynamicList(depth, StockBox.Live, ref changed)
        )
        {
            _racks.Verify();
            return ReadOwners(depth, checkColliders: true, verifyStaticColliders: true) || changed;
        }

        return changed;
    }

    private bool TryVerifySpecificDirtyOwners(DepthGame depth, ref bool changed)
    {
        foreach (Component owner in _dirtyOwners)
        {
            if (owner == null)
            {
                return false;
            }

            if (!_entries.TryGetValue(owner, out Entry? entry))
            {
                return false;
            }

            if (
                entry.Verify(
                    this,
                    depth,
                    specificDirty: true,
                    globalDirty: false,
                    forceRecollect: _forceRecollectOwners.Contains(owner),
                    checkColliders: false,
                    verifyStaticColliders: true
                )
            )
            {
                entry.Version++;
                changed = true;
            }
        }

        return true;
    }

    private bool TryVerifyDynamicList<T>(DepthGame depth, IReadOnlyList<T> owners, ref bool changed)
        where T : Component
    {
        for (int i = 0; i < owners.Count; i++)
        {
            T owner = owners[i];
            if (owner == null)
            {
                continue;
            }

            if (_dirtyOwners.Contains(owner))
            {
                continue;
            }

            if (!_entries.TryGetValue(owner, out Entry? entry))
            {
                return false;
            }

            if (entry.VerifyDynamic(this, depth))
            {
                entry.Version++;
                changed = true;
            }
        }

        return true;
    }

    private bool ReadOwners(DepthGame depth, bool checkColliders, bool verifyStaticColliders)
    {
        bool changed = false;
        _next.Clear();
        int fixtureCount = 0;
        if (depth.fixtures?.all is { } fixtures)
        {
            fixtureCount = fixtures.Count;
            for (int i = 0; i < fixtures.Count; i++)
            {
                DepthFixture fixture = fixtures[i];
                StaticFixtureVisitCount++;
                changed |= ReadOwner(depth, fixture, checkColliders, verifyStaticColliders);
            }
        }

        _fixtureCount = fixtureCount;
        _doorCount = Door.Live.Count;
        for (int i = 0; i < Door.Live.Count; i++)
        {
            changed |= ReadOwner(depth, Door.Live[i], checkColliders, verifyStaticColliders);
        }

        _boxCount = StockBox.Live.Count;
        for (int i = 0; i < StockBox.Live.Count; i++)
        {
            changed |= ReadOwner(depth, StockBox.Live[i], checkColliders, verifyStaticColliders);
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

    private bool ReadOwner(
        DepthGame depth,
        Component owner,
        bool checkColliders,
        bool verifyStaticColliders
    )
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
            _dirtyOwners.Contains(owner),
            _recollectAll,
            _forceRecollectAll || _forceRecollectOwners.Contains(owner),
            checkColliders,
            verifyStaticColliders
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
            HierarchyWalkCount++;
            CollectStructuralColliders(entry.Owner.transform, entry.Owner);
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

    private void CollectStructuralColliders(Transform? node, Component owner)
    {
        if (node == null)
        {
            return;
        }

        bool isRoot = ReferenceEquals(node, owner.transform);
        if (!isRoot && IsExcludedSubtree(node, owner))
        {
            return;
        }

        _nodeColliders.Clear();
        node.GetComponents(_nodeColliders);
        for (int i = 0; i < _nodeColliders.Count; i++)
        {
            Collider collider = _nodeColliders[i];
            if (collider != null)
            {
                _colliders.Add(collider);
            }
        }

        int childCount = node.childCount;
        for (int i = 0; i < childCount; i++)
        {
            CollectStructuralColliders(node.GetChild(i), owner);
        }
    }

    private static bool IsExcludedSubtree(Transform node, Component owner) =>
        node.GetComponent<ShelfItem>() != null
        || node.GetComponent<Product>() != null
        || node.GetComponent<StockBatchRoot>() != null
        || node.GetComponent<RobotVac>() != null
        || (node.GetComponent<StockBox>() is { } box && !ReferenceEquals(box, owner));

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

        internal bool VerifyDynamic(RobotObstacleIndex index, DepthGame depth)
        {
            OwnerPose pose = ReadPose();
            bool poseChanged = pose != _pose;
            bool swingingDoor = Owner is Door && (pose.Flags & 4) != 0;
            bool racksChanged = Owner is StockBox && _rackVersion != index._racks.Version;
            if (!poseChanged && !swingingDoor && !racksChanged && !_needsRecollect && _collected)
            {
                return false;
            }

            return VerifyCore(
                index,
                depth,
                pose,
                poseChanged,
                specificDirty: false,
                globalDirty: false,
                forceRecollect: false,
                checkColliders: false,
                verifyStaticColliders: true
            );
        }

        internal bool Verify(
            RobotObstacleIndex index,
            DepthGame depth,
            bool specificDirty,
            bool globalDirty,
            bool forceRecollect,
            bool checkColliders,
            bool verifyStaticColliders
        )
        {
            OwnerPose pose = ReadPose();
            bool poseChanged = pose != _pose;
            return VerifyCore(
                index,
                depth,
                pose,
                poseChanged,
                specificDirty,
                globalDirty,
                forceRecollect,
                checkColliders,
                verifyStaticColliders
            );
        }

        private bool VerifyCore(
            RobotObstacleIndex index,
            DepthGame depth,
            OwnerPose pose,
            bool poseChanged,
            bool specificDirty,
            bool globalDirty,
            bool forceRecollect,
            bool checkColliders,
            bool verifyStaticColliders
        )
        {
            bool replaced =
                !ReferenceEquals(_pose.Unit, pose.Unit) || !ReferenceEquals(_pose.Def, pose.Def);
            bool treeChanged = !_collected || replaced || !TreeMatches();
            if (specificDirty)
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
                || (globalDirty && forceRecollect)
                || (_unknownFixture && pose.Active);
            bool recollected = false;
            if (recollect)
            {
                _needsRecollect = false;
                recollected = index.Collect(this, onlyIfChanged: !treeChanged && !forceRecollect);
            }
            else if ((checkColliders || globalDirty) && pose.Active)
            {
                recollected = index.Collect(this, onlyIfChanged: true);
            }

            if (recollected && Owner is Door door)
            {
                pose = pose with { Unit = door.leaf };
            }

            bool ownerChanged = poseChanged || specificDirty || globalDirty || treeChanged;
            bool eligible = pose.Active && Eligible(index, pose, ownerChanged);
            _pose = pose;
            bool changed = poseChanged || eligible != _eligible || recollected;
            _eligible = eligible;
            if (
                eligible
                && (
                    Owner is not DepthFixture
                    || poseChanged
                    || recollected
                    || specificDirty
                    || verifyStaticColliders
                )
            )
            {
                changed |= VerifyColliders(index);
            }

            return changed;
        }

        private bool VerifyColliders(RobotObstacleIndex index)
        {
            bool changed = false;
            foreach (ColliderEntry collider in _solids)
            {
                index.ColliderVerifyCount++;
                changed |= collider.Verify();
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
                    root.rotation,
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
                    root.rotation,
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
                    root.rotation,
                    IsBoxHeld(box) || RobotFloorOverlay.ExcludedLayer(box.gameObject.layer) ? 1 : 0
                ),
                _ => default,
            };
        }

        private static bool IsBoxHeld(StockBox box)
        {
            Carryable? carry = box.GetComponent<Carryable>();
            return carry != null && carry.IsHeld;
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
            _nodes.Add(new Node(root, root.parent));

            for (Transform parent = root.parent; parent != null; parent = parent.parent)
            {
                _nodes.Add(new Node(parent, parent.parent));
            }

            foreach (Collider collider in colliders)
            {
                if (collider != null)
                {
                    _solids.Add(new ColliderEntry(collider, Owner));
                    AddColliderAncestors(collider.transform, root);
                }
            }

            _rackParent =
                Owner is StockBox && Owner.GetComponentInParent<StorageRack>(true) != null;
            _collected = true;
        }

        private void AddColliderAncestors(Transform leaf, Transform root)
        {
            for (
                Transform node = leaf;
                node != null && !ReferenceEquals(node, root);
                node = node.parent
            )
            {
                if (!ContainsNode(node))
                {
                    _nodes.Add(new Node(node, node.parent));
                }
            }
        }

        private bool ContainsNode(Transform target)
        {
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (ReferenceEquals(_nodes[i].Transform, target))
                {
                    return true;
                }
            }

            return false;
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
        private readonly List<RackHeader> _racks = new(16);

        internal int Version { get; private set; }

        internal void Clear()
        {
            _verified.Clear();
            _current.Clear();
            _racks.Clear();
            Version++;
        }

        internal bool HasStructuralChange()
        {
            if (StorageRack.All.Count != _racks.Count)
            {
                return true;
            }

            int spotIndex = 0;
            for (int i = 0; i < StorageRack.All.Count; i++)
            {
                StorageRack rack = StorageRack.All[i];
                RackHeader previous = _racks[i];
                bool active = rack != null && rack.gameObject.activeInHierarchy;
                if (
                    !ReferenceEquals(rack, previous.Rack)
                    || active != previous.Active
                    || (active && rack!.transform.localToWorldMatrix != previous.Matrix)
                )
                {
                    return true;
                }

                if (!active)
                {
                    continue;
                }

                int count = rack!.spots.Count;
                if (count != previous.SpotCount)
                {
                    return true;
                }

                for (int s = 0; s < count; s++)
                {
                    Transform spot = rack.spots[s];
                    if (spot == null)
                    {
                        continue;
                    }

                    if (
                        spotIndex >= _verified.Count
                        || !ReferenceEquals(_verified[spotIndex].Transform, spot)
                    )
                    {
                        return true;
                    }

                    spotIndex++;
                }
            }

            return spotIndex != _verified.Count;
        }

        internal void Verify()
        {
            _current.Clear();
            _racks.Clear();
            for (int i = 0; i < StorageRack.All.Count; i++)
            {
                StorageRack rack = StorageRack.All[i];
                bool active = rack != null && rack.gameObject.activeInHierarchy;
                _racks.Add(
                    new RackHeader(
                        rack,
                        active,
                        active ? rack!.transform.localToWorldMatrix : default,
                        active ? rack!.spots.Count : 0
                    )
                );
                if (!active)
                {
                    continue;
                }

                for (int s = 0; s < rack!.spots.Count; s++)
                {
                    Transform spot = rack.spots[s];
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
    private readonly record struct RackHeader(
        StorageRack? Rack,
        bool Active,
        Matrix4x4 Matrix,
        int SpotCount
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct RackSpot(
        StorageRack Rack,
        Transform Transform,
        Matrix4x4 Matrix
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Node(Transform Transform, Transform? Parent)
    {
        internal bool Matches() => Transform != null && ReferenceEquals(Parent, Transform.parent);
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
        Quaternion Rotation,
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
