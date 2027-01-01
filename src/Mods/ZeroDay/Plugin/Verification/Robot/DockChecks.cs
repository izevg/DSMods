using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using UnityEngine.AI;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Verification;

internal static partial class RobotRegressionChecks
{
    internal static void VerifyRobotDockMoveAndRestore(ShopGame shop, DepthGame depth)
    {
        CleanSystem clean = shop.GetComponent<CleanSystem>();
        VerificationAssert.That(clean != null, "CleanSystem missing on ShopGame.");

        DepthFixture? dock = EnsureDockFixture(
            depth,
            clean!,
            out RobotVac? robot,
            out bool spawnedTemp
        );
        VerificationAssert.That(dock != null && robot != null, "Could not obtain robot dock.");

        PlanPose originalPose = dock!.Pose;
        Vector3 originalPos = dock.transform.position;
        Quaternion originalRot = dock.transform.rotation;
        try
        {
            PlanPose pose2F = FindValid2FDockPose(depth, dock);
            PlanPose alt1FPose = FindValid1FPose(depth, dock, originalPose);

            VerifyActiveMoveGuards(clean!, depth, dock, robot!, originalPos, pose2F, alt1FPose);
            VerifyPlacementPreviewTransitions(depth, dock, robot!, alt1FPose);
            VerifyCrossFloorRestore(clean!, depth, dock, robot!, pose2F, originalPos);
            VerifyFx034StairLipRestoreAndReturn(robot!, dock);
        }
        finally
        {
            RestoreDockFixture(
                clean!,
                depth,
                dock,
                robot,
                spawnedTemp,
                originalPose,
                originalPos,
                originalRot
            );
        }
    }

    private static PlanPose FindValid2FDockPose(DepthGame depth, DepthFixture dock)
    {
        FloorPlanView view = depth.plan.View(depth.g.state.stage, "2F");
        List<PlanFixture> others = depth.fixtures.PlanOthers("2F", depth.g.state.stage, dock);
        List<PlanZone> zones = FixtureRegistry.PlanZones();
        Connectivity baseline = Connectivity.Build(view, others, view.aisle);

        for (float y = 2.0f; y <= 4.8f; y += 0.4f)
        {
            for (float x = 1.6f; x <= 4.4f; x += 0.4f)
            {
                for (int rot = 0; rot < 4; rot++)
                {
                    PlanPose candidate = new(x, y, rot, "2F");
                    if (
                        PlacementRules
                            .Check(view, others, zones, dock.def, candidate, -1, baseline)
                            .Valid
                    )
                    {
                        return candidate;
                    }
                }
            }
        }

        return new PlanPose(2.5f, 3.0f, 0, "2F");
    }

    private static PlanPose FindValid1FPose(
        DepthGame depth,
        DepthFixture dock,
        PlanPose originalPose
    )
    {
        PlanPose fallback = new(
            Mathf.Clamp(originalPose.x + 0.4f, 0.8f, 4.5f),
            Mathf.Clamp(originalPose.y, 1.5f, 5.5f),
            originalPose.rot,
            "1F"
        );
        depth.placement.BeginMove(dock);
        try
        {
            for (float x = 0.8f; x <= 4.4f; x += 0.4f)
            {
                for (float y = 1.6f; y <= 5.6f; y += 0.4f)
                {
                    PlanPose candidate = new(x, y, originalPose.rot, "1F");
                    depth.placement.HoldAt(candidate);
                    if (depth.placement.result.Valid)
                    {
                        return candidate;
                    }
                }
            }
        }
        finally
        {
            depth.placement.Cancel();
        }

        return fallback;
    }

    private static void VerifyActiveMoveGuards(
        CleanSystem clean,
        DepthGame depth,
        DepthFixture dock,
        RobotVac robot,
        Vector3 originalPos,
        PlanPose pose2F,
        PlanPose alt1FPose
    )
    {
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        PlacementResult? ruleCleaning = clean.PlaceRule(dock.def, pose2F, dock);
        VerificationAssert.That(
            ruleCleaning.HasValue && !ruleCleaning.Value.Valid,
            "PlaceRule allowed moving active cleaning dock to 2F."
        );
        string? moveCleaning = depth.MoveFixture(dock, pose2F, carryStock: false);
        VerificationAssert.That(
            !string.IsNullOrEmpty(moveCleaning)
                && string.Equals(dock.Level, "1F", StringComparison.Ordinal)
                && (dock.transform.position - originalPos).sqrMagnitude < 0.0001f,
            "MoveFixture mutated dock while cleaning."
        );

        robot.mode = RobotVac.Mode.Docking;
        PlacementResult? ruleDocking = clean.PlaceRule(dock.def, alt1FPose, dock);
        VerificationAssert.That(
            ruleDocking.HasValue && !ruleDocking.Value.Valid,
            "PlaceRule allowed moving dock while docking."
        );
        VerificationAssert.That(
            !string.IsNullOrEmpty(depth.MoveFixture(dock, alt1FPose, carryStock: false)),
            "MoveFixture allowed moving dock while docking."
        );

        robot.Park();
        PlacementResult? ruleDocked = clean.PlaceRule(dock.def, alt1FPose, dock);
        VerificationAssert.That(
            !ruleDocked.HasValue || ruleDocked.Value.Valid,
            "PlaceRule blocked a valid docked move."
        );
        string? moveDocked = depth.MoveFixture(dock, alt1FPose, carryStock: false);
        VerificationAssert.That(
            moveDocked == null,
            $"MoveFixture blocked docked move: {moveDocked}"
        );
    }

    private static void VerifyPlacementPreviewTransitions(
        DepthGame depth,
        DepthFixture dock,
        RobotVac robot,
        PlanPose fixedAimPose
    )
    {
        PlacementModel model = new(depth);
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        depth.placement.BeginMove(dock);
        try
        {
            depth.placement.HoldAt(fixedAimPose);
            VerificationAssert.That(
                !depth.placement.result.Valid && !model.Valid,
                "Placement preview should be invalid while robot is active."
            );

            robot.Park();
            depth.placement.Tick();
            VerificationAssert.That(
                depth.placement.result.Valid && model.Valid,
                "Placement preview stayed cached invalid after robot docked without moving aim."
            );

            robot.Unpark();
            robot.mode = RobotVac.Mode.Cleaning;
            depth.placement.Tick();
            VerificationAssert.That(
                !depth.placement.result.Valid && !model.Valid,
                "Placement preview stayed cached valid after robot departed without moving aim."
            );
        }
        finally
        {
            depth.placement.Cancel();
            robot.Park();
        }
    }

    private static void VerifyCrossFloorRestore(
        CleanSystem clean,
        DepthGame depth,
        DepthFixture dock,
        RobotVac robot,
        PlanPose pose2F,
        Vector3 saved1FPos
    )
    {
        robot.Park();
        string? movedTo2F = depth.MoveFixture(dock, pose2F, carryStock: false);
        VerificationAssert.That(
            movedTo2F == null,
            $"Could not move docked dock to 2F: {movedTo2F}"
        );
        Physics.SyncTransforms();

        DirtGrid grid1F = clean.Grid("1F");
        DirtGrid grid2F = clean.Grid("2F");
        VerificationAssert.That(grid1F != null && grid2F != null, "1F or 2F DirtGrid missing.");

        Vector2 plan1F = PlanSpace.FromUnity(saved1FPos);
        grid1F!.Add(plan1F.x, plan1F.y, 0.3f, 0.6f);
        float sum1FBefore = GridSum(grid1F);

        Vector2 plan2F = new(pose2F.x, pose2F.y);
        grid2F!.Add(plan2F.x, plan2F.y, 0.3f, 0.6f);
        float sum2FBefore = GridSum(grid2F);
        VerificationAssert.That(
            sum2FBefore > 0.01f,
            "2F DirtGrid accepted zero dirt; stage-2 disposable seed is missing 2F floor mask."
        );

        AssertCrossFloorRestoreParks(robot, dock.id, null, saved1FPos);
        AssertCrossFloorRestoreParks(robot, dock.id, string.Empty, saved1FPos);
        AssertCrossFloorRestoreParks(robot, dock.id, RobotVac.Mode.Cleaning.ToString(), saved1FPos);

        robot.Tick(0.1f);
        VerificationAssert.That(
            Mathf.Abs(GridSum(grid1F) - sum1FBefore) < 0.0001f,
            "1F dirt grid changed during recovered 2F robot tick."
        );

        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.position = PlanSpace.ToUnity(plan2F.x, plan2F.y, PlanSpace.FloorY("2F"));
        robot.Wipe(0.25f);
        VerificationAssert.That(
            Mathf.Abs(GridSum(grid1F) - sum1FBefore) < 0.0001f && GridSum(grid2F) < sum2FBefore,
            "2F wipe did not clean exclusively 2F dirt grid."
        );
    }

    private static void VerifyFx034StairLipRestoreAndReturn(RobotVac robot, DepthFixture dock)
    {
        robot.Park();
        RobotFloorMap.InvalidateAll();

        // Exact fx034 saved pose on the 2F stair ramp from hshop_main.clean.json.
        Vector3 fx034World = PlanSpace.ToUnity(6.081664f, 6.937706f, 3.271924f);
        var fx034Save = new RobotSave
        {
            dock = dock.id,
            state = nameof(RobotVac.Mode.Returning),
            x = fx034World.x,
            y = fx034World.y,
            z = fx034World.z,
            yaw = 180f,
        };

        robot.Restore(fx034Save);

        Vector3 recoveredPos = robot.transform.position;
        Vector2 recoveredPlan = PlanSpace.FromUnity(recoveredPos);
        VerificationAssert.That(
            !robot.Home
                && robot.mode is RobotVac.Mode.Returning or RobotVac.Mode.Docking
                && robot.corners.Count > 0,
            $"fx034 restore failed to preserve Returning intent with active 2F route (home={robot.Home}, mode={robot.mode}, corners={robot.corners.Count})."
        );
        VerificationAssert.That(
            recoveredPlan.y <= 6.72f
                && Mathf.Abs(recoveredPos.y - (PlanSpace.FloorY("2F") + 0.001f)) <= 0.025f
                && RobotClearance.TryFloorHeight(robot, recoveredPos, out _),
            $"fx034 restore did not project onto flat 2F floor behind stair lip (plan=({recoveredPlan.x:F3},{recoveredPlan.y:F3}), y={recoveredPos.y:F4})."
        );

        // Verify rolling directly back onto the stair lip is rejected.
        VerificationAssert.That(
            !RobotClearance.CanRoll(robot, recoveredPos, fx034World, dockLane: false),
            "RobotClearance.CanRoll permitted rolling onto 2F stair ramp."
        );

        const float dt = 1f / 60f;
        int ticks = RunFx034ReturnLoop(robot, dt, out float maxLandingY);
        VerificationAssert.That(
            robot.Home && maxLandingY <= 6.72f,
            $"fx034 did not dock cleanly on 2F without touching stair lip (home={robot.Home}, mode={robot.mode}, ticks={ticks}, maxLandingY={maxLandingY:F4})."
        );
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_FX034 recoveredPlan=({0:F3},{1:F3}) y={2:F4} maxLandingY={3:F4} ticks={4} docked=True",
                recoveredPlan.x,
                recoveredPlan.y,
                recoveredPos.y,
                maxLandingY,
                ticks
            )
        );
    }

    private static int RunFx034ReturnLoop(RobotVac robot, float dt, out float maxLandingY)
    {
        int ticks = 0;
        maxLandingY = 0f;
        float expected2F = PlanSpace.FloorY("2F") + 0.001f;
        while (!robot.Home && ticks < 3600)
        {
            robot.Tick(dt);
            ticks++;
            Vector3 cur = robot.transform.position;
            Vector2 curPlan = PlanSpace.FromUnity(cur);
            if (curPlan.x >= 5.3f)
            {
                maxLandingY = Mathf.Max(maxLandingY, curPlan.y);
            }

            if (robot.mode != RobotVac.Mode.Docking)
            {
                VerificationAssert.That(
                    Mathf.Abs(cur.y - expected2F) <= 0.025f
                        && RobotClearance.TryFloorHeight(robot, cur, out _),
                    $"fx034 lost flat 2F support at tick {ticks}: plan=({curPlan.x:F3},{curPlan.y:F3}), y={cur.y:F4}."
                );
            }
        }

        return ticks;
    }

    private static void AssertCrossFloorRestoreParks(
        RobotVac robot,
        string dockId,
        string? state,
        Vector3 saved1FPos
    )
    {
        var mismatched = new RobotSave
        {
            dock = dockId,
            state = state,
            x = saved1FPos.x,
            y = 0.1f,
            z = saved1FPos.z,
            yaw = 0f,
        };
        robot.Restore(mismatched);

        VerificationAssert.That(
            robot.Home
                && Mathf.Abs(robot.charge) < 0.001f
                && string.Equals(
                    PlanSpace.Level(robot.transform.position.y),
                    "2F",
                    StringComparison.Ordinal
                ),
            $"Mismatched cross-floor Restore (state='{state ?? "<null>"}') did not park on 2F with reset charge."
        );
    }

    private static void RestoreDockFixture(
        CleanSystem clean,
        DepthGame depth,
        DepthFixture? dock,
        RobotVac? robot,
        bool spawnedTemp,
        PlanPose originalPose,
        Vector3 originalPos,
        Quaternion originalRot
    )
    {
        robot?.Park();
        if (spawnedTemp)
        {
            if (robot != null)
            {
                clean.robots.Remove(robot);
                UnityEngine.Object.Destroy(robot.gameObject);
            }

            if (dock != null)
            {
                depth.fixtures.all.Remove(dock);
                UnityEngine.Object.Destroy(dock.gameObject);
            }

            RobotFloorMap.InvalidateAll();
            return;
        }

        if (dock != null)
        {
            dock.transform.SetPositionAndRotation(originalPos, originalRot);
            if (dock.record != null)
            {
                dock.record.x = originalPose.x;
                dock.record.y = originalPose.y;
                dock.record.rot = originalPose.rot;
                dock.record.level = originalPose.level;
                dock.record.z = originalPose.z;
            }

            robot?.Park();
            RobotFloorMap.InvalidateAll();
        }
    }

    private static DepthFixture? EnsureDockFixture(
        DepthGame depth,
        CleanSystem clean,
        out RobotVac? robot,
        out bool spawnedTemp
    )
    {
        for (int i = 0; i < clean.robots.Count; i++)
        {
            RobotVac existing = clean.robots[i];
            if (
                existing != null
                && existing.dock != null
                && !existing.dock.Hidden
                && string.Equals(existing.dock.Level, "1F", StringComparison.Ordinal)
            )
            {
                robot = existing;
                spawnedTemp = false;
                return existing.dock;
            }
        }

        FurnitureDef? dockDef = depth.catalog.Get("robot_vacuum");
        if (dockDef == null)
        {
            foreach (FurnitureDef def in depth.catalog.defs)
            {
                if (def != null && CleanSystem.IsDock(def))
                {
                    dockDef = def;
                    break;
                }
            }
        }

        VerificationAssert.That(dockDef != null, "No robot dock FurnitureDef in catalog.");
        PlanPose pose = FindClearTempDockPose(depth, dockDef!);
        DepthFixture spawned = depth.fixtures.Spawn(dockDef!, pose, "__hs_verify_dock__", null);
        Physics.SyncTransforms();
        robot = clean.robots.Find(r => r != null && r.dock == spawned);
        if (robot != null)
        {
            EnsureDockLaneClear(depth, spawned, robot);
        }

        spawnedTemp = true;
        return spawned;
    }

    private static void EnsureDockLaneClear(DepthGame depth, DepthFixture dock, RobotVac robot)
    {
        robot.ParkPose(out Vector3 park, out _);
        if (RobotClearance.CanRoll(robot, robot.ExitPoint, park, dockLane: true))
        {
            return;
        }

        FloorPlanView view = depth.plan.View(depth.g.state.stage, "1F");
        List<PlanFixture> others = depth.fixtures.PlanOthers("1F", depth.g.state.stage, dock);
        List<PlanZone> zones = FixtureRegistry.PlanZones();
        Connectivity baseline = Connectivity.Build(view, others, view.aisle);
        float floorY = PlanSpace.FloorY("1F");

        for (float y = 10.4f; y >= 1.6f; y -= 0.4f)
        {
            for (float x = 0.8f; x <= 4.6f; x += 0.4f)
            {
                for (int rot = 0; rot < 4; rot++)
                {
                    PlanPose candidate = new(x, y, rot, "1F");
                    if (
                        !PlacementRules
                            .Check(view, others, zones, dock.def, candidate, -1, baseline)
                            .Valid
                    )
                    {
                        continue;
                    }

                    robot.Park();
                    if (depth.MoveFixture(dock, candidate, carryStock: false) != null)
                    {
                        continue;
                    }

                    Physics.SyncTransforms();
                    robot.ParkPose(out Vector3 nextPark, out _);
                    Vector3 nextExit = robot.ExitPoint;
                    if (
                        RobotClearance.TryFloorHeight(floorY, nextExit, null, out _)
                        && RobotClearance.CanRoll(robot, nextExit, nextPark, dockLane: true)
                    )
                    {
                        return;
                    }
                }
            }
        }
    }

    private static PlanPose FindClearTempDockPose(DepthGame depth, FurnitureDef dockDef)
    {
        FloorPlanView view = depth.plan.View(depth.g.state.stage, "1F");
        List<PlanFixture> others = depth.fixtures.PlanOthers("1F", depth.g.state.stage, null);
        List<PlanZone> zones = FixtureRegistry.PlanZones();
        Connectivity baseline = Connectivity.Build(view, others, view.aisle);
        float floorY = PlanSpace.FloorY("1F");

        int[] rotations = [2, 1, 3, 0];
        for (float y = 2.4f; y <= 9.6f; y += 0.4f)
        {
            for (float x = 1.4f; x <= 4.4f; x += 0.4f)
            {
                for (int r = 0; r < rotations.Length; r++)
                {
                    int rot = rotations[r];
                    PlanPose candidate = new(x, y, rot, "1F");
                    if (
                        !PlacementRules
                            .Check(view, others, zones, dockDef, candidate, -1, baseline)
                            .Valid
                    )
                    {
                        continue;
                    }

                    Vector3 worldPos = FixtureRegistry.MountPosition(dockDef, candidate);
                    Quaternion worldRot = Quaternion.Euler(0f, PlanSpace.Yaw(rot), 0f);
                    Vector3 forward = worldRot * Vector3.forward;
                    Vector3 exit = worldPos + forward * (0.28f + RobotVac.ExitDistance);
                    Vector3 approach = exit + forward * 0.4f;
                    if (
                        RobotClearance.TryFloorHeight(floorY, exit, null, out _)
                        && RobotClearance.TryFloorHeight(floorY, approach, null, out _)
                    )
                    {
                        return candidate;
                    }
                }
            }
        }

        return new PlanPose(2.0f, 3.0f, 0, "1F");
    }
}
