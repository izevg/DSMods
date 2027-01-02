using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.RobotReplayFixtures;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ObstacleOverlayReplayTests
{
    [Fact]
    public void IndexedDoorSnapPublishesChangedClassificationAtSameFrameBarrier()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject(PlanSpace.ToUnity(0.8f, 0.8f, 0.1f));
        Door door = scene.AddComponent<Door>(go);
        scene.AddBox(go, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.1f)));
        FakeUnityObject.SetField(door, "leaf", scene.GetComponent<BoxCollider>(go)!);
        Door.Live.Add(door);
        try
        {
            DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
            RobotFloorGrid grid = SupportedGrid();
            var index = new RobotObstacleIndex();
            var publication = new RobotObstacleIndex.Publication();
            VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);
            Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));

            FakeUnityObject.SetField(door, "target", 90f);
            index.MarkDirty(door, recollect: false);
            VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);

            Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        }
        finally
        {
            Door.Live.Remove(door);
        }
    }

    [Fact]
    public void IndexedStageVisibilityPublishesWhenTheLastFixtureDisappears()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject(PlanSpace.ToUnity(0.8f, 0.8f, 0.1f));
        DepthFixture fixture = scene.AddComponent<DepthFixture>(go);
        fixture.original = true;
        scene.AddBox(go, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.4f)));
        DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
        depth.fixtures = new FixtureRegistry(depth);
        depth.fixtures.all.Add(fixture);
        RobotFloorGrid grid = SupportedGrid();
        var index = new RobotObstacleIndex();
        var publication = new RobotObstacleIndex.Publication();
        VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);
        Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));

        scene.SetActive(go, false);
        index.MarkDirty(fixture, recollect: false);
        VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);

        Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.Equal(1, index.CollectionCount);
    }

    [Fact]
    public void RefreshDynamicBarrierReevaluatesMovedStockBoxWithinSameFrame()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        (GameObject boxObject, _) = scene.CreateGameObject(PlanSpace.ToUnity(0.8f, 0.8f, 0.1f));
        StockBox box = scene.AddComponent<StockBox>(boxObject);
        scene.AddBox(boxObject, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.4f)));
        StockBox.Live.Add(box);
        RobotFloorMap.InvalidateAll();
        try
        {
            DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
            RobotVac robot = CreatePublishedRobot(depth, out RobotFloorGrid grid);
            var world = new TestRobotWorld(
                PlanSpace.ToUnity(0.4f, 0.4f, 0.101f),
                Quaternion.identity,
                InitialClockSeconds,
                static (_, _) => true
            );
            world.AdvanceFrame(Dt);
            using IDisposable worldScope = RobotWorld.UseForTest(world);

            Assert.True(
                RobotFloorMap.TryGetGrid(
                    robot,
                    out RobotFloorGrid? firstRead,
                    out _,
                    allowSync: false,
                    refreshDynamic: false
                )
            );
            Assert.Same(grid, firstRead);
            Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
            Assert.True(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));

            // Move StockBox within the SAME frame without calling MarkDirty.
            scene.SetPose(boxObject, PlanSpace.ToUnity(1.4f, 1.4f, 0.1f), Quaternion.identity);

            Assert.True(
                RobotFloorMap.TryGetGrid(
                    robot,
                    out RobotFloorGrid? barrierRead,
                    out _,
                    allowSync: false,
                    refreshDynamic: true
                )
            );
            Assert.Same(grid, barrierRead);
            Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
            Assert.False(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
        }
        finally
        {
            StockBox.Live.Remove(box);
            RobotFloorMap.InvalidateAll();
        }
    }

    [Fact]
    public void GlobalMarkDirtyPicksUpNewBoxColliderAddedToExistingObjectWithoutTransformChange()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject(PlanSpace.ToUnity(0.8f, 0.8f, 0.1f));
        DepthFixture fixture = scene.AddComponent<DepthFixture>(go);
        fixture.original = true;
        scene.AddBox(go, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.4f)));
        DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
        depth.fixtures = new FixtureRegistry(depth);
        depth.fixtures.all.Add(fixture);
        RobotFloorGrid grid = SupportedGrid();
        var index = new RobotObstacleIndex();
        var publication = new RobotObstacleIndex.Publication();

        VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);
        Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.True(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
        Assert.Equal(1, index.CollectionCount);

        // Add a second BoxCollider directly onto the same tracked GameObject (no transform/childCount change).
        Vector3 delta = PlanSpace.ToUnity(1.4f, 1.4f, 0.1f) - PlanSpace.ToUnity(0.8f, 0.8f, 0.1f);
        scene.AddBox(go, new Bounds(delta, new Vector3(0.4f, 0.2f, 0.4f)));
        index.MarkDirty(owner: null, recollect: false);

        VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);
        Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.False(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
        Assert.Equal(2, index.CollectionCount);
    }

    [Fact]
    public void RefreshDynamicWithoutMarkDirtyPicksUpNewBoxColliderOnExistingTransformAtFrame100()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject(PlanSpace.ToUnity(0.8f, 0.8f, 0.1f));
        DepthFixture fixture = scene.AddComponent<DepthFixture>(go);
        fixture.original = true;
        scene.AddBox(go, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.4f)));
        RobotFloorMap.InvalidateAll();
        try
        {
            DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
            depth.fixtures = new FixtureRegistry(depth);
            depth.fixtures.all.Add(fixture);
            RobotVac robot = CreatePublishedRobot(depth, out RobotFloorGrid grid);
            var world = new TestRobotWorld(
                PlanSpace.ToUnity(0.4f, 0.4f, 0.101f),
                Quaternion.identity,
                InitialClockSeconds,
                static (_, _) => true
            );
            world.AdvanceFrame(Dt);
            using IDisposable worldScope = RobotWorld.UseForTest(world);

            Assert.True(
                RobotFloorMap.TryGetGrid(
                    robot,
                    out RobotFloorGrid? initialRead,
                    out _,
                    allowSync: false,
                    refreshDynamic: false
                )
            );
            Assert.Same(grid, initialRead);
            Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
            Assert.True(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));

            // Add a new BoxCollider to the existing tracked GameObject without Transform change or MarkDirty.
            Vector3 delta =
                PlanSpace.ToUnity(1.4f, 1.4f, 0.1f) - PlanSpace.ToUnity(0.8f, 0.8f, 0.1f);
            scene.AddBox(go, new Bounds(delta, new Vector3(0.4f, 0.2f, 0.4f)));

            for (int f = 1; f < 100; f++)
            {
                world.AdvanceFrame(Dt);
            }

            Assert.True(
                RobotFloorMap.TryGetGrid(
                    robot,
                    out RobotFloorGrid? frame100Read,
                    out _,
                    allowSync: false,
                    refreshDynamic: true
                )
            );
            Assert.Same(grid, frame100Read);
            Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
            Assert.False(grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
        }
        finally
        {
            RobotFloorMap.InvalidateAll();
        }
    }

    [Fact]
    public void SteadyStateSkipsStaticFixturesAndShelfProductsWhileDetectingRealMoves()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
        depth.fixtures = new FixtureRegistry(depth);
        (
            GameObject shelfGo,
            DepthFixture shelf,
            Transform shelfRoot,
            Transform slotTransform,
            Door door,
            GameObject boxGo,
            StockBox box
        ) = SeedSteadyStateScene(scene, depth);
        try
        {
            RobotFloorGrid grid = SupportedGrid();
            var index = new RobotObstacleIndex();
            var publication = new RobotObstacleIndex.Publication();
            VerifyAgainstFullScan(depth, grid, index, publication, frame: 0);
            int initialCollections = index.CollectionCount;
            int initialColliderVerifies = index.ColliderVerifyCount;

            AttachProductCollider<ShelfItem>(scene, slotTransform);
            AttachProductCollider<Product>(scene, shelfRoot);

            for (int f = 1; f <= 10; f++)
            {
                index.Verify(depth, frame: f, force: false);
            }

            Assert.Equal(initialCollections, index.CollectionCount);
            Assert.Equal(initialColliderVerifies, index.ColliderVerifyCount);
            int quietVisits = index.StaticFixtureVisitCount;
            int quietWalks = index.HierarchyWalkCount;
            index.Verify(depth, frame: 11, force: false);
            Assert.Equal(quietVisits, index.StaticFixtureVisitCount);
            Assert.Equal(quietWalks, index.HierarchyWalkCount);
            Assert.Equal(initialColliderVerifies, index.ColliderVerifyCount);

            // Owner-local door dirty must NOT visit static fixtures or walk their hierarchies.
            FakeUnityObject.SetField(door, "target", 90f);
            index.MarkDirty(door, recollect: false);
            index.Verify(depth, frame: 12, force: false);
            Assert.Equal(quietVisits, index.StaticFixtureVisitCount);
            Assert.Equal(quietWalks, index.HierarchyWalkCount);
            Assert.Equal(initialCollections, index.CollectionCount);

            // Global non-recollect dirty broadcast must NOT rebuild static shelves with product children.
            index.MarkDirty(owner: null, recollect: false);
            index.Verify(depth, frame: 13, force: false);
            Assert.Equal(initialCollections, index.CollectionCount);

            scene.SetPose(shelfGo, PlanSpace.ToUnity(0.6f, 1.2f, 0.1f), Quaternion.identity);
            index.MarkDirty(shelf, recollect: false);
            scene.SetPose(boxGo, PlanSpace.ToUnity(1.5f, 1.2f, 0.1f), Quaternion.identity);

            VerifyAgainstFullScan(depth, grid, index, publication, frame: 14);
            Assert.True(grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
            Assert.False(grid.IsPointWalkable(new Planar(0.6f, 1.2f)));
            Assert.True(grid.IsPointWalkable(new Planar(1.1f, 0.6f)));
            Assert.True(grid.IsPointWalkable(new Planar(1.5f, 0.6f)));
            Assert.False(grid.IsPointWalkable(new Planar(1.5f, 1.2f)));
        }
        finally
        {
            Door.Live.Remove(door);
            StockBox.Live.Remove(box);
        }
    }

    [Fact]
    public void TryPickNearestDirtAndCarryablePickupDoNotScanAllStaticFixturesOnClean12FixtureShop()
    {
        using var bindings = new IndexedOverlayBindings();
        using var scene = new CounterRuntimeHarness();
        DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
        depth.fixtures = new FixtureRegistry(depth);
        (_, _, _, _, Door door, GameObject boxGo, StockBox box) = SeedSteadyStateScene(
            scene,
            depth
        );
        Carryable carry = scene.AddComponent<Carryable>(boxGo);
        RobotFloorMap.InvalidateAll();
        try
        {
            RobotVac robot = CreatePublishedRobot(depth, out RobotFloorGrid grid);
            robot.mode = RobotVac.Mode.Cleaning;
            FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());
            Assert.True(grid.TryCellOf(1.0f, 1.2f, out int dirtCx, out int dirtCy));
            SeedBlock(robot.sys.Grid("1F"), dirtCx / 4, dirtCy / 4, 0.45f);
            var world = new TestRobotWorld(
                PlanSpace.ToUnity(0.4f, 1.2f, 0.101f),
                Quaternion.identity,
                InitialClockSeconds,
                static (_, _) => true
            );
            world.AdvanceFrame(Dt);
            using IDisposable worldScope = RobotWorld.UseForTest(world);
            RobotRuntime state = RobotVacState.GetOrCreateState(robot);

            // Frame 1: initial full scan visits all 12 static fixtures once.
            Assert.True(RobotFloorMap.TryGetGrid(robot, out _, out _, false, false));
            RobotObstacleIndex? index = RobotFloorMap.GetObstacleIndexForTest(robot.sys);
            Assert.NotNull(index);
            Assert.Equal(12, index!.StaticFixtureVisitCount);
            Assert.False(grid.IsPointWalkable(new Planar(1.5f, 0.6f)));

            // Frame 2: ordinary TryPickNearestDirt (refreshDynamic: true) scans 0 static fixtures.
            world.AdvanceFrame(Dt);
            Assert.True(RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f));
            Assert.Equal(12, index.StaticFixtureVisitCount);

            // Frame 3: Carryable.Pickup on StockBox marks only that box dirty -> 0 static fixture visits.
            world.AdvanceFrame(Dt);
            InvokeCarryablePickup(carry);
            Assert.True(RobotFloorMap.TryGetGrid(robot, out _, out _, false, true));
            Assert.Equal(12, index.StaticFixtureVisitCount);
            Assert.True(grid.IsPointWalkable(new Planar(1.5f, 0.6f)));

            // Frame 16 (first amortized sweep cadence): sweeps at most 4 static fixtures, never all 12.
            AdvanceFrames(world, 13);
            Assert.True(RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f));
            Assert.Equal(16, index.StaticFixtureVisitCount);
        }
        finally
        {
            Door.Live.Remove(door);
            StockBox.Live.Remove(box);
            RobotFloorMap.InvalidateAll();
        }
    }

    private static void InvokeCarryablePickup(Carryable carry)
    {
        typeof(Carryable).GetProperty(nameof(Carryable.IsHeld))!.SetValue(carry, true);
        Action<Carryable, bool> afterCarryable = CounterRuntimeHarness.GetCompiled<
            Action<Carryable, bool>
        >(
            typeof(RobotObstaclePatches),
            nameof(RobotObstaclePatches.AfterCarryableChange),
            [typeof(Carryable), typeof(bool)]
        );
        afterCarryable(carry, true);
    }

    private static void AdvanceFrames(TestRobotWorld world, int count)
    {
        for (int i = 0; i < count; i++)
        {
            world.AdvanceFrame(Dt);
        }
    }

    private static (
        GameObject ShelfGo,
        DepthFixture Shelf,
        Transform ShelfRoot,
        Transform SlotTransform,
        Door Door,
        GameObject BoxGo,
        StockBox Box
    ) SeedSteadyStateScene(CounterRuntimeHarness scene, DepthGame depth)
    {
        (GameObject shelfGo, Transform shelfRoot) = scene.CreateGameObject(
            PlanSpace.ToUnity(0.6f, 0.6f, 0.1f)
        );
        DepthFixture shelf = scene.AddComponent<DepthFixture>(shelfGo);
        shelf.original = true;
        scene.AddBox(shelfGo, new Bounds(Vector3.zero, new Vector3(0.3f, 0.2f, 0.3f)));
        (GameObject slotGo, Transform slotTransform) = scene.CreateGameObject(
            PlanSpace.ToUnity(0.6f, 0.6f, 0.5f)
        );
        scene.AddComponent<ShelfSlot>(slotGo);
        scene.SetParent(slotTransform, shelfRoot);
        depth.fixtures.all.Add(shelf);

        for (int i = 1; i < 12; i++)
        {
            (GameObject fGo, _) = scene.CreateGameObject(
                PlanSpace.ToUnity(0.3f + i * 0.12f, 1.7f, 0.1f)
            );
            DepthFixture fixture = scene.AddComponent<DepthFixture>(fGo);
            fixture.original = true;
            scene.AddBox(fGo, new Bounds(Vector3.zero, new Vector3(0.1f, 0.2f, 0.1f)));
            depth.fixtures.all.Add(fixture);
        }

        (GameObject doorGo, _) = scene.CreateGameObject(PlanSpace.ToUnity(1.1f, 0.6f, 0.1f));
        Door door = scene.AddComponent<Door>(doorGo);
        scene.AddBox(doorGo, new Bounds(Vector3.zero, new Vector3(0.3f, 0.2f, 0.1f)));
        FakeUnityObject.SetField(door, "leaf", scene.GetComponent<BoxCollider>(doorGo)!);
        Door.Live.Add(door);

        (GameObject boxGo, _) = scene.CreateGameObject(PlanSpace.ToUnity(1.5f, 0.6f, 0.1f));
        StockBox box = scene.AddComponent<StockBox>(boxGo);
        scene.AddBox(boxGo, new Bounds(Vector3.zero, new Vector3(0.3f, 0.2f, 0.3f)));
        StockBox.Live.Add(box);
        return (shelfGo, shelf, shelfRoot, slotTransform, door, boxGo, box);
    }

    private static void AttachProductCollider<T>(CounterRuntimeHarness scene, Transform parent)
        where T : Component
    {
        (GameObject go, Transform transform) = scene.CreateGameObject(
            PlanSpace.ToUnity(0.6f, 0.6f, 0.5f)
        );
        scene.AddComponent<T>(go);
        scene.AddBox(go, new Bounds(Vector3.zero, new Vector3(0.2f, 0.2f, 0.2f)));
        scene.SetParent(transform, parent);
    }

    private static RobotVac CreatePublishedRobot(DepthGame depth, out RobotFloorGrid grid)
    {
        ShopGame shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.state = new GameState { stage = 1 };
        var dirtGrid = new DirtGrid("1F", 0f, 0f, 2.0f, 2.0f);
        Array.Fill(dirtGrid.floor, true);
        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        clean.g = shop;
        clean.d = depth;
        FakeUnityObject.SetField(
            clean,
            nameof(CleanSystem.grids),
            new Dictionary<string, DirtGrid>(StringComparer.Ordinal) { ["1F"] = dirtGrid }
        );
        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "1F" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.sys = clean;
        robot.dock = dock;
        grid = SupportedGrid();
        RobotFloorMap.RegisterPublishedLevelForTest(clean, shop, depth, stage: 1, "1F", grid);
        return robot;
    }

    internal static void VerifyAgainstFullScan(
        DepthGame depth,
        RobotFloorGrid grid,
        RobotObstacleIndex index,
        RobotObstacleIndex.Publication publication,
        int frame
    )
    {
        index.Verify(depth, frame);
        publication.Refresh(index, grid, "1F", force: false);
        var full = SupportedGrid();
        var scan = CounterRuntimeHarness.GetCompiled<
            Func<RobotFloorGrid, DepthGame, string, int?, int>
        >(
            typeof(RobotFloorOverlay),
            nameof(RobotFloorOverlay.Refresh),
            [typeof(RobotFloorGrid), typeof(DepthGame), typeof(string), typeof(int?)]
        );
        scan(full, depth, "1F", null);

        for (int y = 0; y < full.Height; y++)
        {
            for (int x = 0; x < full.Width; x++)
            {
                Assert.Equal(full.IsSolidObstacle(x, y), grid.IsSolidObstacle(x, y));
                Assert.Equal(full.IsWalkable(x, y), grid.IsWalkable(x, y));
            }
        }
    }

    internal static RobotFloorGrid SupportedGrid()
    {
        var grid = new RobotFloorGrid(originX: 0, originY: 0, width: 32, height: 32);
        grid.BeginStaticBuild();
        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                grid.SetFloorSupport(x, y, supported: true);
            }
        }

        grid.FinalizeStaticErosion();
        return grid;
    }
}

internal sealed class IndexedOverlayBindings : IDisposable
{
    private readonly ExactPatchScope _harmony = new("zeroday.tests.robot.obstacle.index");

    internal IndexedOverlayBindings()
    {
        Patch(
            typeof(RobotObstacleIndex),
            "Collect",
            "CollectStructuralColliders",
            "IsExcludedSubtree"
        );
        Patch(typeof(DepthFixture), "get_Hidden", "get_Level", "get_Pose");
        PatchNested(
            "Entry",
            "ReadPose",
            "IsBoxHeld",
            "Rebuild",
            "AddColliderAncestors",
            "AppendTo"
        );
        PatchNested("ColliderEntry", "Verify", "ReadShape");
        PatchNested("Node", "Matches");
        PatchNested("RackSpots", "Verify", "HasStructuralChange");
        Type collider = AccessTools.Inner(typeof(RobotObstacleIndex), "ColliderEntry");
        Patch(AccessTools.Constructor(collider, [typeof(Collider), typeof(Component)]));
        Patch(
            AccessTools.DeclaredMethod(
                typeof(RobotFloorOverlay),
                "IsStored",
                [typeof(StockBox), typeof(bool)]
            )
        );
    }

    public void Dispose() => _harmony.Dispose();

    private void PatchNested(string type, params string[] methods) =>
        Patch(AccessTools.Inner(typeof(RobotObstacleIndex), type), methods);

    private void Patch(Type type, params string[] methods)
    {
        foreach (string method in methods)
        {
            Patch(AccessTools.DeclaredMethod(type, method));
        }
    }

    private void Patch(MethodBase method) =>
        _harmony.Patch(
            method,
            transpiler: new HarmonyMethod(typeof(IndexedOverlayBindings), nameof(ReplaceUnityCalls))
        );

    private static IEnumerable<CodeInstruction> ReplaceUnityCalls(
        IEnumerable<CodeInstruction> input
    )
    {
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(input))
        {
            if (instruction.operand is MethodInfo method && Replacement(method) is { } call)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = call;
            }

            yield return instruction;
        }
    }

    private static MethodInfo? Replacement(MethodInfo method)
    {
        if (
            method.DeclaringType == typeof(Component)
            && string.Equals(
                method.Name,
                nameof(Component.GetComponentInParent),
                StringComparison.Ordinal
            )
        )
        {
            return AccessTools
                .DeclaredMethod(typeof(IndexedOverlayBindings), nameof(ParentComponent))
                .MakeGenericMethod(method.GetGenericArguments());
        }

        if (
            method.DeclaringType == typeof(Component)
            && method.IsGenericMethod
            && string.Equals(method.Name, nameof(Component.GetComponents), StringComparison.Ordinal)
            && method.GetParameters().Length == 1
        )
        {
            return UnitySceneFixture
                .FindBinding(nameof(UnitySceneFixture.StubComponents))!
                .MakeGenericMethod(method.GetGenericArguments());
        }

        if (
            method.DeclaringType == typeof(Component)
            && method.IsGenericMethod
            && string.Equals(
                method.Name,
                nameof(Component.GetComponentsInChildren),
                StringComparison.Ordinal
            )
        )
        {
            return UnitySceneFixture
                .FindBinding(nameof(UnitySceneFixture.StubGetComponentsInChildrenList))!
                .MakeGenericMethod(method.GetGenericArguments());
        }

        if (
            method.DeclaringType == typeof(GameObject)
            && string.Equals(method.Name, "get_activeSelf", StringComparison.Ordinal)
        )
        {
            return UnitySceneFixture.FindBinding(nameof(UnitySceneFixture.StubIsActive));
        }

        string? name = (method.DeclaringType, method.Name) switch
        {
            (var t, "get_IsHeld") when t == typeof(StockBox) => nameof(Held),
            (var t, nameof(PlanSpace.Pose)) when t == typeof(PlanSpace) => nameof(FixturePose),
            (var t, "get_Leaf") when t == typeof(Door) => nameof(Leaf),
            (var t, nameof(StorageRack.SpotOf)) when t == typeof(StorageRack) => nameof(SpotOf),
            _ => null,
        };
        return name == null
            ? null
            : AccessTools.DeclaredMethod(typeof(IndexedOverlayBindings), name);
    }

    private static T? ParentComponent<T>(Component component, bool _)
        where T : Component => UnitySceneFixture.StubComponentGetInParent<T>(component);

    private static PlanPose FixturePose(Transform transform)
    {
        Vector3 p = UnitySceneFixture.StubGetPosition(transform);
        Vector2 plan = PlanSpace.FromUnity(p);
        return new PlanPose(plan.x, plan.y, 0, PlanSpace.Level(p.y));
    }

    private static bool Held(StockBox box) =>
        UnitySceneFixture.StubComponentGet<Carryable>(box)?.IsHeld ?? false;

    private static BoxCollider? Leaf(Door door) =>
        UnitySceneFixture.StubComponentGet<BoxCollider>(door);

    private static Transform? SpotOf(StorageRack rack, StockBox box) =>
        CounterRuntimeHarness.GetCompiled<Func<StorageRack, StockBox, Transform?>>(
            typeof(StorageRack),
            nameof(StorageRack.SpotOf),
            [typeof(StockBox)]
        )(rack, box);
}
