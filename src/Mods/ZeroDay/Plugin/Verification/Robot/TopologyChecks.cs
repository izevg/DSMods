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
    private static IEnumerator RunPhysicalObstructionSkipAndDockScenario(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 goal,
        Vector3 dir
    )
    {
        RobotVac robot = ctx.Robot;
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for physical obstacle check.");

        ctx.PlayerTf.position = start + Vector3.up * 6.0f;
        DestroyBlockers(ctx.Blockers);
        ctx.Blockers.Add(SpawnBlocker("HsVerifyPhysicalWall", start + dir * 0.25f, dir));
        Physics.SyncTransforms();

        Vector2 goalPlan = PlanSpace.FromUnity(goal);
        grid1F!.Add(goalPlan.x, goalPlan.y, 0.3f, 0.6f);
        VerificationAssert.That(
            TryComputeDirtBlockKey(grid1F, goal, out int targetKey)
                && TryComputeDirtBlockKey(grid1F, start, out int startKey)
                && targetKey != startKey,
            "Physical skip scenario requires distinct DirtGrid block keys for start and target."
        );

        robot.skip.Clear();
        ResetRobotSegment(robot, RobotVac.Mode.Cleaning, start, goal, dir);
        robot.target = goal;

        int minSkipTick = 1 + CountTicksToReachDeadline(1.5f, 1f / 60f);
        List<RobotDrive.SkipObservation> observations = RunTimedCleaningSkipLoop(
            robot,
            minSkipTick,
            maxSkipTick: minSkipTick + 2,
            expectBlockedSkip: true,
            robot.blockedSkips,
            scenarioName: "1.5s physical wall blocked skip"
        );
        AssertDriveSkipObservation(
            grid1F,
            observations,
            targetKey,
            expectBlockedSkip: true,
            "1.5s physical wall blocked skip"
        );

        DestroyBlockers(ctx.Blockers);
        Physics.SyncTransforms();
        RobotFloorMap.InvalidateAll();
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        yield return WaitForCleanReturnDock(robot);
    }

    private static IEnumerator RunB2ErodedMarginEscapeAndExhaustionScenario(
        RobotVerifyContext ctx,
        Vector3 start
    )
    {
        RobotVac robot = ctx.Robot;
        RobotRuntime state = PrepareB2ErodedMarginStart(ctx, start);
        const float dt = 1f / 60f;
        int escapeTicks = 0;
        while (!robot.Home && escapeTicks < 2400)
        {
            robot.Tick(dt);
            escapeTicks++;
            if (escapeTicks % 60 == 0)
            {
                yield return null;
            }
        }

        VerificationAssert.That(
            robot.Home && !state.Progress.IsReturnRecoveryExhausted,
            $"B2 regression: robot trapped in 17.5cm eroded margin (home={robot.Home}, mode={robot.mode}, pos={robot.transform.position}, ticks={escapeTicks})."
        );

        VerifyB2BoxedInExhaustion(ctx, state, start, dt);
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_B2 escaped=True docked=True boxedExhausted=True escapeTicks={0}",
                escapeTicks
            )
        );
    }

    private static RobotRuntime PrepareB2ErodedMarginStart(RobotVerifyContext ctx, Vector3 start)
    {
        RobotVac robot = ctx.Robot;
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        VerificationAssert.That(
            RobotFloorMap.TryGetGrid(robot, out RobotFloorGrid? grid) && grid != null,
            "B2 live check requires 1F RobotFloorGrid."
        );

        Vector2 basePlan = PlanSpace.FromUnity(start);
        VerificationAssert.That(
            grid!.TryCellOf(basePlan.x, basePlan.y, out int cx, out int cy)
                && grid.IsWalkable(cx, cy)
                && grid.IsWalkable(cx - 1, cy),
            "B2 live check requires adjacent walkable cells on 1F."
        );

        float floorY = PlanSpace.FloorY("1F") + RobotDockGuard.FloorHoverOffset;
        Planar cellCentre = grid.CellCentre(cx, cy);
        Vector3 marginStart = PlanSpace.ToUnity(cellCentre.X, cellCentre.Y, floorY);
        grid.MarkObstacleRect(
            cellCentre.X + 0.175f,
            cellCentre.Y - 0.30f,
            cellCentre.X + 0.55f,
            cellCentre.Y + 0.30f
        );
        VerificationAssert.That(
            !grid.IsPointWalkable(cellCentre),
            "B2 setup expected marginStart cell to be eroded."
        );

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(marginStart, Quaternion.identity);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        RobotReturn.Repath(robot, state);
        VerificationAssert.That(
            state.JoiningFloorGrid && robot.corners.Count > 0,
            $"B2 setup expected JoiningFloorGrid=True with active route (joining={state.JoiningFloorGrid}, corners={robot.corners.Count})."
        );
        return state;
    }

    private static void VerifyB2BoxedInExhaustion(
        RobotVerifyContext ctx,
        RobotRuntime state,
        Vector3 start,
        float dt
    )
    {
        RobotVac robot = ctx.Robot;
        RobotFloorMap.InvalidateAll();
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Returning;
        robot.transform.SetPositionAndRotation(start, Quaternion.identity);
        DestroyBlockers(ctx.Blockers);
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyB2Box1", start + Vector3.forward * 0.22f, Vector3.forward)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyB2Box2", start + Vector3.back * 0.22f, Vector3.back)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyB2Box3", start + Vector3.left * 0.22f, Vector3.left)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyB2Box4", start + Vector3.right * 0.22f, Vector3.right)
        );
        Physics.SyncTransforms();

        try
        {
            state.Progress.ResetReturnEpisode();
            for (
                int episode = 0;
                episode < 4 && !state.Progress.IsReturnRecoveryExhausted;
                episode++
            )
            {
                RobotReturn.Repath(robot, state);
                for (int t = 0; t < 260 && !state.ReturnPath.Pending; t++)
                {
                    robot.Tick(dt);
                }
            }

            VerificationAssert.That(
                state.Progress.IsReturnRecoveryExhausted,
                $"B2 regression: boxed-in returning robot stayed exhausted=False (failedReplans={state.Progress.FailedReturnReplans})."
            );
        }
        finally
        {
            DestroyBlockers(ctx.Blockers);
            Physics.SyncTransforms();
            robot.Park();
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static IEnumerator RunB3LooseStockBoxDetourScenario(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 dir
    )
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for B3 check.");
        ResolveB3Corridor(
            ctx,
            start,
            dir,
            out Vector3 robotStart,
            out Vector3 boxPos,
            out Vector3 stainPos,
            out dir
        );

        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        StockBox? spawnedBox = null;
        try
        {
            int targetBlock = SetupB3BoxAndDirt(
                ctx,
                grid1F,
                robotStart,
                boxPos,
                stainPos,
                dir,
                out spawnedBox,
                out int detourCorners,
                out int revBeforeMove,
                out int skipsBefore
            );
            yield return RunB3CleanAndVerifyTopology(
                ctx.Robot,
                grid1F,
                spawnedBox!,
                boxPos,
                targetBlock,
                detourCorners,
                revBeforeMove,
                skipsBefore
            );
        }
        finally
        {
            if (spawnedBox != null)
            {
                UnityEngine.Object.DestroyImmediate(spawnedBox.gameObject);
            }

            Physics.SyncTransforms();
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static void ResolveB3Corridor(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 dir,
        out Vector3 robotStart,
        out Vector3 boxPos,
        out Vector3 stainPos,
        out Vector3 resolvedDir
    )
    {
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        VerificationAssert.That(
            RobotFloorMap.TryGetGrid(ctx.Robot, out RobotFloorGrid? grid) && grid != null,
            "1F RobotFloorGrid missing for B3 check."
        );

        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
        robotStart = start + dir * 0.15f;
        boxPos = start + dir * 1.00f;
        stainPos = start + dir * 2.00f;
        resolvedDir = dir;

        if (
            !RobotFloorMap.IsPointWalkable(ctx.Robot, boxPos - right * 0.55f)
            && !RobotFloorMap.IsPointWalkable(ctx.Robot, boxPos + right * 0.55f)
        )
        {
            FindWideOpenCorridor(
                ctx.Shop,
                ctx.Robot,
                grid!,
                out robotStart,
                out boxPos,
                out stainPos,
                out resolvedDir
            );
        }
    }

    private static int SetupB3BoxAndDirt(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        Vector3 robotStart,
        Vector3 boxPos,
        Vector3 stainPos,
        Vector3 dir,
        out StockBox? spawnedBox,
        out int detourCorners,
        out int revBeforeMove,
        out int skipsBefore
    )
    {
        RobotVac robot = ctx.Robot;
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();

        Vector2 stainPlan = PlanSpace.FromUnity(stainPos);
        SeedDirtBlockAtPlan(grid1F, stainPlan.x, stainPlan.y, 0.40f, out int targetBlock);

        var contents = new BoxContents
        {
            productId = "manga_01",
            count = 1,
            size = BoxSize.Manga,
            opened = false,
        };
        spawnedBox = ctx.Shop.world.SpawnBox(contents, boxPos, Quaternion.identity);
        VerificationAssert.That(spawnedBox != null, "B3 failed to spawn real StockBox.");
        Rigidbody? body = spawnedBox!.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.isKinematic = true;
        }

        Physics.SyncTransforms();

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(
            robotStart,
            Quaternion.LookRotation(dir, Vector3.up)
        );
        skipsBefore = robot.blockedSkips;

        VerificationAssert.That(
            robot.PickTarget(0.08f),
            "B3 regression: PickTarget failed to find route around loose StockBox."
        );
        detourCorners = robot.corners.Count;
        revBeforeMove = RobotFloorMap.GetRevision(robot);
        return targetBlock;
    }

    private static IEnumerator RunB3CleanAndVerifyTopology(
        RobotVac robot,
        DirtGrid grid1F,
        StockBox spawnedBox,
        Vector3 boxPos,
        int targetBlock,
        int detourCorners,
        int revBeforeMove,
        int skipsBefore
    )
    {
        const float dt = 1f / 60f;
        int bx = targetBlock % grid1F.BlocksW;
        int by = targetBlock / grid1F.BlocksW;
        int ticks = 0;
        while (ticks < 1200)
        {
            robot.Tick(dt);
            ticks++;
            if (grid1F.BlockMean(bx, by, out _, out _) < 0.08f)
            {
                break;
            }

            if (ticks % 60 == 0)
            {
                yield return null;
            }
        }

        float remaining = grid1F.BlockMean(bx, by, out _, out _);
        VerificationAssert.That(
            remaining < 0.08f && robot.blockedSkips == skipsBefore,
            $"B3 regression: robot failed to detour around StockBox and clean stain (remaining={remaining:F3}, blockedSkipsDelta={robot.blockedSkips - skipsBefore}, mode={robot.mode}, ticks={ticks})."
        );

        VerifyB3MoveAndHeldRevision(robot, spawnedBox, boxPos, revBeforeMove);
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_B3 detourCorners={0} cleanedRemaining={1:F3} blockedSkips=0 moveBumpedRev=True heldExempt=True ticks={2}",
                detourCorners,
                remaining,
                ticks
            )
        );
    }

    private static void VerifyB3MoveAndHeldRevision(
        RobotVac robot,
        StockBox spawnedBox,
        Vector3 boxPos,
        int revBeforeMove
    )
    {
        spawnedBox.transform.position = boxPos + Vector3.right * 0.25f;
        Physics.SyncTransforms();
        RobotFloorMap.TryGetGrid(robot, out _, out _, allowSync: false, refreshDynamic: true);
        int revAfterMove = RobotFloorMap.GetRevision(robot);
        VerificationAssert.That(
            revAfterMove != revBeforeMove,
            $"B3 regression: moving StockBox did not bump topology revision ({revBeforeMove} -> {revAfterMove})."
        );

        HsLayers.SetRecursive(spawnedBox.gameObject, HsLayers.Held);
        Physics.SyncTransforms();
        RobotFloorMap.TryGetGrid(robot, out _, out _, allowSync: false, refreshDynamic: true);
        int revAfterHeld = RobotFloorMap.GetRevision(robot);
        VerificationAssert.That(
            revAfterHeld != revAfterMove,
            "B3 regression: switching StockBox to Held layer did not clear it from dynamic overlay."
        );
    }

    private static IEnumerator RunM6CrossBoundarySkipOnlySourceScenario(RobotVerifyContext ctx)
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for M6 check.");
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        int sourceBx = -1;
        int sourceBy = -1;
        VerificationAssert.That(
            RobotFloorMap.TryGetGrid(ctx.Robot, out RobotFloorGrid? grid)
                && grid != null
                && TryFindOpenTwoBlockPair(grid!, grid1F!, out sourceBx, out sourceBy),
            "M6 check could not find open adjacent 1F block pair."
        );

        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        try
        {
            VerifyM6CrossBoundarySkipCore(ctx, grid1F, sourceBx, sourceBy);
            yield return null;
        }
        finally
        {
            DestroyBlockers(ctx.Blockers);
            Physics.SyncTransforms();
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static void VerifyM6CrossBoundarySkipCore(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        int sourceBx,
        int sourceBy
    )
    {
        RobotVac robot = ctx.Robot;
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();

        int sourceBlock = sourceBy * grid1F.BlocksW + sourceBx;
        int adjBlock = (sourceBy - 1) * grid1F.BlocksW + sourceBx;
        grid1F.Set(sourceBx * 4 + 1, sourceBy * 4, 0.80f);
        grid1F.Set(sourceBx * 4 + 2, sourceBy * 4, 0.80f);

        float floorY = PlanSpace.FloorY("1F") + RobotDockGuard.FloorHoverOffset;
        Vector3 startPos = PlanSpace.ToUnity(
            grid1F.CentreX(sourceBx * 4 + 1),
            grid1F.CentreY(sourceBy * 4 - 4),
            floorY
        );
        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(startPos, Quaternion.identity);

        VerificationAssert.That(robot.PickTarget(0.08f), "M6 setup: PickTarget returned false.");
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        bool hasStandBlock = TryComputeDirtBlockKey(grid1F, robot.target, out int standBlock);
        VerificationAssert.That(
            state.TargetBlockId == sourceBlock && hasStandBlock && standBlock == adjBlock,
            $"M6 setup mismatch: sourceBlock={sourceBlock}, stateTarget={state.TargetBlockId}, standBlock={standBlock}, expectedAdj={adjBlock}."
        );

        TriggerM6BlockedSkipAndVerifyAdjacentPick(
            ctx,
            grid1F,
            startPos,
            sourceBx,
            sourceBy,
            sourceBlock,
            adjBlock,
            state
        );
    }

    private static void TriggerM6BlockedSkipAndVerifyAdjacentPick(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        Vector3 startPos,
        int sourceBx,
        int sourceBy,
        int sourceBlock,
        int adjBlock,
        RobotRuntime state
    )
    {
        RobotVac robot = ctx.Robot;
        Vector3 dirToGoal = robot.corners[0] - startPos;
        dirToGoal.y = 0f;
        Vector3 blockDir = dirToGoal.sqrMagnitude > 1e-4f ? dirToGoal.normalized : Vector3.back;
        robot.transform.rotation = Quaternion.LookRotation(blockDir, Vector3.up);
        DestroyBlockers(ctx.Blockers);
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyM6WallF", startPos + Vector3.forward * 0.22f, Vector3.forward)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyM6WallB", startPos + Vector3.back * 0.22f, Vector3.back)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyM6WallL", startPos + Vector3.left * 0.22f, Vector3.left)
        );
        ctx.Blockers.Add(
            SpawnBlocker("HsVerifyM6WallR", startPos + Vector3.right * 0.22f, Vector3.right)
        );
        Physics.SyncTransforms();

        int skipsBefore = robot.blockedSkips;
        for (int tick = 0; tick < 240 && robot.blockedSkips == skipsBefore; tick++)
        {
            robot.Tick(1f / 60f);
        }

        VerificationAssert.That(
            robot.blockedSkips > skipsBefore
                && robot.skip.ContainsKey(sourceBlock)
                && !robot.skip.ContainsKey(adjBlock),
            $"M6 regression: failed approach blacklisted adjacent block {adjBlock} (skipKeys=[{string.Join(",", robot.skip.Keys)}])."
        );

        DestroyBlockers(ctx.Blockers);
        Physics.SyncTransforms();
        SeedDirtBlockAtPlan(
            grid1F,
            grid1F.CentreX(sourceBx * 4 + 1),
            grid1F.CentreY((sourceBy - 1) * 4 + 1),
            0.40f,
            out int seededAdj
        );
        VerificationAssert.That(seededAdj == adjBlock, "M6 adjacent seed mismatch.");

        robot.mode = RobotVac.Mode.Cleaning;
        VerificationAssert.That(
            robot.PickTarget(0.08f) && state.TargetBlockId == adjBlock,
            $"M6 regression: fresh dirt in adjacent block {adjBlock} was not immediately selected (selected={state.TargetBlockId})."
        );

        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_M6 sourceBlock={0} standBlock={1} skippedOnlySource=True adjacentPickedImmediately=True",
                sourceBlock,
                adjBlock
            )
        );
    }

    private static void RunM7CloserProductiveContactScenario(RobotVerifyContext ctx)
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for M7 check.");
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        int sx = -1;
        int sy = -1;
        VerificationAssert.That(
            RobotFloorMap.TryGetGrid(ctx.Robot, out RobotFloorGrid? grid)
                && grid != null
                && TryFindOpenM7Origin(grid!, grid1F!, out sx, out sy),
            "M7 check could not find open 1F patch."
        );

        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        try
        {
            SeedAndVerifyM7Live(ctx.Robot, grid1F, sx, sy);
        }
        finally
        {
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
        }
    }

    private static void SeedAndVerifyM7Live(RobotVac robot, DirtGrid grid1F, int sx, int sy)
    {
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();

        int nearBx = sx / 4;
        int nearBy = sy / 4 + 1;
        int farBx = sx / 4 + 2;
        int farBy = sy / 4;
        int nearBlock = nearBy * grid1F.BlocksW + nearBx;
        int farBlock = farBy * grid1F.BlocksW + farBx;

        for (int y = nearBy * 4; y < nearBy * 4 + 4; y++)
        {
            for (int x = nearBx * 4; x < nearBx * 4 + 4; x++)
            {
                grid1F.Set(x, y, 0.18f);
            }
        }

        grid1F.Set(sx + 5, sy, 0.75f);
        grid1F.Set(sx + 5, sy + 1, 0.75f);

        float floorY = PlanSpace.FloorY("1F") + RobotDockGuard.FloorHoverOffset;
        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(
            PlanSpace.ToUnity(grid1F.CentreX(sx), grid1F.CentreY(sy), floorY),
            Quaternion.identity
        );

        VerificationAssert.That(
            robot.PickTarget(0.08f),
            "M7 live check: PickTarget returned false."
        );
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        VerificationAssert.That(
            state.TargetBlockId == nearBlock,
            $"M7 regression on 1F: selected block {state.TargetBlockId} instead of closer productive block {nearBlock} (farBlock={farBlock})."
        );
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_M7 chosenBlock={0} nearBlock={1} farBlock={2}",
                state.TargetBlockId,
                nearBlock,
                farBlock
            )
        );
    }

    private static IEnumerator RunR2_2SkipClearAfterParkAndBoxMoveScenario(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 dir
    )
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for R2-2 check.");
        ResolveB3Corridor(
            ctx,
            start,
            dir,
            out Vector3 robotStart,
            out _,
            out Vector3 stainPos,
            out Vector3 resolvedDir
        );

        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        StockBox? bulkBox = null;
        try
        {
            VerifyR2_2FailParkControlAndBoxMove(
                ctx,
                grid1F,
                robotStart,
                stainPos,
                resolvedDir,
                out bulkBox
            );
            yield return null;
        }
        finally
        {
            if (bulkBox != null)
            {
                UnityEngine.Object.DestroyImmediate(bulkBox.gameObject);
            }

            Physics.SyncTransforms();
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static void VerifyR2_2FailParkControlAndBoxMove(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        Vector3 robotStart,
        Vector3 stainPos,
        Vector3 dir,
        out StockBox? bulkBox
    )
    {
        RobotVac robot = ctx.Robot;
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();
        Vector2 stainPlan = PlanSpace.FromUnity(stainPos);
        SeedDirtBlockAtPlan(grid1F, stainPlan.x, stainPlan.y, 0.40f, out int targetBlock);

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(
            robotStart,
            Quaternion.LookRotation(dir, Vector3.up)
        );
        VerificationAssert.That(
            robot.PickTarget(0.08f),
            "R2-2 setup expected initial PickTarget to succeed before placing Bulk box."
        );

        bulkBox = ctx.Shop.world.SpawnBox(
            new BoxContents
            {
                productId = "manga_01",
                count = 1,
                size = BoxSize.Bulk,
                opened = false,
            },
            stainPos,
            Quaternion.identity
        );
        VerificationAssert.That(bulkBox != null, "R2-2 failed to spawn real Bulk StockBox.");
        if (bulkBox!.GetComponent<Rigidbody>() is { } rb)
        {
            rb.isKinematic = true;
        }

        Physics.SyncTransforms();
        int skipsBefore = robot.blockedSkips;
        for (int tick = 0; tick < 2000 && robot.mode != RobotVac.Mode.Docked; tick++)
        {
            robot.Tick(1f / 60f);
        }

        if (robot.mode != RobotVac.Mode.Docked)
        {
            robot.Park();
        }

        VerificationAssert.That(
            robot.blockedSkips > skipsBefore && robot.skip.ContainsKey(targetBlock),
            $"R2-2 setup expected blocked skip on block {targetBlock} before Park (skipsDelta={robot.blockedSkips - skipsBefore}, keys=[{string.Join(",", robot.skip.Keys)}])."
        );

        VerifyR2_2ControlAndClearedToggle(robot, bulkBox, stainPos, dir, targetBlock);
    }

    private static void VerifyR2_2ControlAndClearedToggle(
        RobotVac robot,
        StockBox bulkBox,
        Vector3 stainPos,
        Vector3 dir,
        int targetBlock
    )
    {
        // Primary R2-2 path: move the Bulk box 2m away IMMEDIATELY after Park (no intermediate
        // Toggle on the old revision) and verify manual Toggle clears the stale skip before TTL.
        int revBeforeMove = RobotFloorMap.GetRevision(robot);
        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
        bulkBox.transform.position = stainPos + right * 2.0f;
        Physics.SyncTransforms();

        string? afterMoveMsg = robot.Toggle();
        int revAfterMove = RobotFloorMap.GetRevision(robot);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        VerificationAssert.That(
            revAfterMove != revBeforeMove
                && string.IsNullOrEmpty(afterMoveMsg)
                && robot.mode == RobotVac.Mode.Leaving
                && !robot.skip.ContainsKey(targetBlock)
                && state.TargetBlockId == targetBlock,
            $"R2-2 regression: moving Bulk box 2m away after Park did not clear stale skip on Toggle (rev={revBeforeMove}->{revAfterMove}, msg={afterMoveMsg ?? "<null>"}, mode={robot.mode}, target={state.TargetBlockId}, expected={targetBlock})."
        );

        // Control path: record skip at current revision, Park, leave box stationary -> Toggle keeps skip.
        robot.skip[targetBlock] = Time.time + 60f;
        state.RecordSkipRevision(revAfterMove);
        robot.Park();
        string? controlMsg = robot.Toggle();
        VerificationAssert.That(
            !string.IsNullOrEmpty(controlMsg)
                && robot.mode == RobotVac.Mode.Docked
                && robot.skip.ContainsKey(targetBlock),
            $"R2-2 control regression: stationary Bulk box did not preserve skip after Park (msg={controlMsg ?? "<null>"}, mode={robot.mode})."
        );

        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_R2_2 targetBlock={0} rev={1}->{2} immediateMoveCleared=True controlSkipped=True",
                targetBlock,
                revBeforeMove,
                revAfterMove
            )
        );
    }

    private static void RunN1CleanSystemDestroyEvictionScenario(RobotVerifyContext ctx)
    {
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        VerificationAssert.That(
            RobotFloorMap.HasCachedOwner(ctx.Clean),
            "N1 setup expected live CleanSystem to be cached."
        );

        var tempGo = new GameObject("HsVerifyTempCleanSystem");
        CleanSystem tempClean = tempGo.AddComponent<CleanSystem>();
        var dummyGrid = new RobotFloorGrid(0f, 0f, 8, 8);
        RobotFloorMap.RegisterOwnerForTest(tempClean, "1F", dummyGrid);
        VerificationAssert.That(
            RobotFloorMap.HasCachedOwner(tempClean),
            "N1 setup expected temp CleanSystem to be cached."
        );

        UnityEngine.Object.DestroyImmediate(tempGo);

        int nativeNullCached = RobotFloorMap.CountRetainedDestroyedOwners();
        VerificationAssert.That(
            !RobotFloorMap.HasCachedOwner(tempClean)
                && nativeNullCached == 0
                && RobotFloorMap.HasCachedOwner(ctx.Clean),
            $"N1 regression: CleanSystem.OnDestroy failed to evict destroyed owner cleanly (tempCached={RobotFloorMap.HasCachedOwner(tempClean)}, nativeNullCached={nativeNullCached}, liveCached={RobotFloorMap.HasCachedOwner(ctx.Clean)})."
        );

        ModuleHost.Log?.LogInfo(
            "[ModProbeDiag] ROBOT_N1 evictedDestroyed=True nativeNullCached=0 liveOwnerPreserved=True"
        );
    }

    private static void FindWideOpenCorridor(
        ShopGame shop,
        RobotVac robot,
        RobotFloorGrid grid,
        out Vector3 start,
        out Vector3 boxPos,
        out Vector3 stainPos,
        out Vector3 dir
    )
    {
        float floorY = PlanSpace.FloorY("1F") + RobotDockGuard.FloorHoverOffset;
        Vector3[] dirs = [Vector3.forward, Vector3.back, Vector3.left, Vector3.right];
        for (int cy = 12; cy < grid.Height - 12; cy += 2)
        {
            for (int cx = 12; cx < grid.Width - 12; cx += 2)
            {
                if (!grid.IsWalkable(cx, cy))
                {
                    continue;
                }

                Planar p = grid.CellCentre(cx, cy);
                Vector3 candidateStart = PlanSpace.ToUnity(p.X, p.Y, floorY);
                if (!shop.ShopInteriorContains(candidateStart + Vector3.up * 0.3f))
                {
                    continue;
                }

                for (int d = 0; d < dirs.Length; d++)
                {
                    Vector3 candDir = dirs[d];
                    Vector3 candRight = Vector3.Cross(Vector3.up, candDir).normalized;
                    Vector3 candBox = candidateStart + candDir * 0.85f;
                    Vector3 candStain = candidateStart + candDir * 1.80f;
                    if (
                        RobotFloorMap.IsPointWalkable(robot, candBox)
                        && RobotFloorMap.IsPointWalkable(robot, candStain)
                        && (
                            RobotFloorMap.IsPointWalkable(robot, candBox + candRight * 0.55f)
                            || RobotFloorMap.IsPointWalkable(robot, candBox - candRight * 0.55f)
                        )
                    )
                    {
                        start = candidateStart;
                        boxPos = candBox;
                        stainPos = candStain;
                        dir = candDir;
                        return;
                    }
                }
            }
        }

        throw new InvalidOperationException("Could not find wide open 1F corridor for B3 check.");
    }

    private static bool TryFindOpenTwoBlockPair(
        RobotFloorGrid grid,
        DirtGrid dirtGrid,
        out int sourceBx,
        out int sourceBy
    )
    {
        for (int by = 3; by < dirtGrid.BlocksH - 2; by++)
        {
            for (int bx = 2; bx < dirtGrid.BlocksW - 2; bx++)
            {
                bool allOpen = true;
                for (int cy = (by - 1) * 4 - 2; cy < (by + 1) * 4 && allOpen; cy++)
                {
                    for (int cx = bx * 4; cx < (bx + 1) * 4; cx++)
                    {
                        if (!grid.IsWalkable(cx, cy) || !dirtGrid.floor[cy * dirtGrid.w + cx])
                        {
                            allOpen = false;
                            break;
                        }
                    }
                }

                if (allOpen)
                {
                    sourceBx = bx;
                    sourceBy = by;
                    return true;
                }
            }
        }

        sourceBx = -1;
        sourceBy = -1;
        return false;
    }

    private static bool TryFindOpenM7Origin(
        RobotFloorGrid grid,
        DirtGrid dirtGrid,
        out int sx,
        out int sy
    )
    {
        for (int syCand = 8; syCand < dirtGrid.h - 12; syCand += 4)
        {
            for (int sxCand = 7; sxCand < dirtGrid.w - 10; sxCand += 4)
            {
                bool open = true;
                for (int dy = -1; dy <= 7 && open; dy++)
                {
                    for (int dx = -3; dx <= 6; dx++)
                    {
                        int cx = sxCand + dx;
                        int cy = syCand + dy;
                        if (!grid.IsWalkable(cx, cy) || !dirtGrid.floor[cy * dirtGrid.w + cx])
                        {
                            open = false;
                            break;
                        }
                    }
                }

                if (open)
                {
                    sx = sxCand;
                    sy = syCand;
                    return true;
                }
            }
        }

        sx = -1;
        sy = -1;
        return false;
    }
}
