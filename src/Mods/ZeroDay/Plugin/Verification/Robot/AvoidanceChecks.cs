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
    internal static IEnumerator VerifyRobotStationaryAvoidance(ShopGame shop, DepthGame depth)
    {
        CleanSystem clean = shop.GetComponent<CleanSystem>();
        VerificationAssert.That(
            clean != null && shop.player != null,
            "CleanSystem or player missing."
        );
        DepthFixture? dock = EnsureDockFixture(
            depth,
            clean!,
            out RobotVac? robot,
            out bool spawnedTemp
        );
        VerificationAssert.That(dock != null && robot != null, "Could not obtain robot.");

        var ctx = new RobotVerifyContext(shop, depth, clean!, dock!, robot!, spawnedTemp);
        try
        {
            if (spawnedTemp)
            {
                ShopNavMesh.Rebuild();
                yield return null;
                yield return null;
            }

            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(clean!);
            RobotVac.GiveWay = true;
            ctx.SuspendPlayerMovement();

            FindOpenInteriorSegment(
                shop,
                robot!,
                out Vector3 start,
                out Vector3 goal,
                out Vector3 dir
            );

            yield return RunTrueNoclipInvarianceScenario(ctx, start, goal, dir);
            yield return RunFx024ShortestDirtScenario(ctx, start, dir);
            yield return RunPhysicalObstructionSkipAndDockScenario(ctx, start, goal, dir);
            yield return RunB2ErodedMarginEscapeAndExhaustionScenario(ctx, start);
            yield return RunB3LooseStockBoxDetourScenario(ctx, start, dir);
            yield return RunR2_2SkipClearAfterParkAndBoxMoveScenario(ctx, start, dir);
            yield return RunM6CrossBoundarySkipOnlySourceScenario(ctx);
            RunM7CloserProductiveContactScenario(ctx);
            yield return RunM8IncrementalColdBuildScenario(ctx, start);
            yield return RunR3_1TwoFloorSharedBudgetScenario(ctx);
            yield return RunR2_3ToggleDuringRebuildScenario(ctx, start);
            RunN1CleanSystemDestroyEvictionScenario(ctx);
        }
        finally
        {
            ctx.Restore();
        }
    }

    private sealed class RobotVerifyContext
    {
        internal ShopGame Shop { get; }

        internal CleanSystem Clean { get; }

        internal DepthGame Depth { get; }

        internal DepthFixture Dock { get; }

        internal RobotVac Robot { get; }

        internal Transform PlayerTf { get; }

        internal List<GameObject> Blockers { get; } = new(2);

        private readonly FirstPersonController _player;
        private readonly CharacterController? _controller;
        private readonly bool _spawnedTemp;
        private readonly bool _savedGiveWay;
        private readonly bool _savedPlayerEnabled;
        private readonly bool _savedCcEnabled;
        private readonly Vector3 _savedPlayerPos;
        private readonly Quaternion _savedPlayerRot;
        private readonly PlanPose _dockPose;
        private readonly Vector3 _dockPos;
        private readonly Quaternion _dockRot;

        internal RobotVerifyContext(
            ShopGame shop,
            DepthGame depth,
            CleanSystem clean,
            DepthFixture dock,
            RobotVac robot,
            bool spawnedTemp
        )
        {
            Shop = shop;
            Clean = clean;
            Depth = depth;
            Dock = dock;
            Robot = robot;
            _player = shop.player!;
            PlayerTf = _player.transform;
            _controller = _player.GetComponent<CharacterController>();
            _spawnedTemp = spawnedTemp;
            _savedGiveWay = RobotVac.GiveWay;
            _savedPlayerEnabled = _player.enabled;
            _savedCcEnabled = _controller != null && _controller.enabled;
            _savedPlayerPos = PlayerTf.position;
            _savedPlayerRot = PlayerTf.rotation;
            _dockPose = dock.Pose;
            _dockPos = dock.transform.position;
            _dockRot = dock.transform.rotation;
        }

        internal void SuspendPlayerMovement()
        {
            // FirstPersonController.Update calls Move while the probe yields frames.
            _player.enabled = false;
            if (_controller != null)
            {
                _controller.enabled = false;
            }
        }

        internal void Restore()
        {
            DestroyBlockers(Blockers);
            RobotVac.GiveWay = _savedGiveWay;
            PlayerTf.SetPositionAndRotation(_savedPlayerPos, _savedPlayerRot);
            if (_controller != null)
            {
                _controller.enabled = _savedCcEnabled;
            }
            _player.enabled = _savedPlayerEnabled;

            RestoreDockFixture(
                Clean,
                Depth,
                Dock,
                Robot,
                _spawnedTemp,
                _dockPose,
                _dockPos,
                _dockRot
            );
        }
    }

    private static IEnumerator RunTrueNoclipInvarianceScenario(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 goal,
        Vector3 dir
    )
    {
        RobotVac robot = ctx.Robot;
        AssertRobotPassabilityComponents(robot);

        const float dt = 1f / 60f;
        float gaveWayBefore = robot.gaveWay;
        int skipsBefore = robot.blockedSkips;

        ctx.PlayerTf.position = start + Vector3.up * 6.0f;
        Physics.SyncTransforms();
        ResetRobotSegment(robot, RobotVac.Mode.Cleaning, start, goal, dir);
        int baselineTicks = 0;
        for (int tick = 1; tick <= 900; tick++)
        {
            robot.Tick(dt);
            baselineTicks = tick;
            if (Vector3.Distance(robot.transform.position, goal) < 0.08f)
            {
                break;
            }
        }

        Vector3 baselineEnd = robot.transform.position;
        VerificationAssert.That(
            Vector3.Distance(baselineEnd, goal) < 0.10f,
            $"Baseline robot did not reach segment goal (dist={Vector3.Distance(baselineEnd, goal):F3})."
        );

        yield return RunCrowdedNoclipComparison(
            ctx,
            start,
            goal,
            dir,
            baselineTicks,
            baselineEnd,
            gaveWayBefore,
            skipsBefore,
            dt
        );
    }

    private static void AssertRobotPassabilityComponents(RobotVac robot)
    {
        BoxCollider? col = robot.GetComponent<BoxCollider>();
        NavMeshObstacle? obs = robot.GetComponent<NavMeshObstacle>();
        VerificationAssert.That(
            col != null && col.isTrigger && obs != null && !obs.enabled && !obs.carving,
            $"Robot passability invariant violated (trigger={col?.isTrigger}, obsEnabled={obs?.enabled}, obsCarving={obs?.carving})."
        );
    }

    private static IEnumerator RunCrowdedNoclipComparison(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 goal,
        Vector3 dir,
        int baselineTicks,
        Vector3 baselineEnd,
        float gaveWayBefore,
        int skipsBefore,
        float dt
    )
    {
        RobotVac robot = ctx.Robot;
        ResetRobotSegment(robot, RobotVac.Mode.Cleaning, start, goal, dir);
        float maxStep = 0f;
        for (int tick = 1; tick <= baselineTicks; tick++)
        {
            Vector3 obstructPos =
                tick < 45 ? robot.transform.position + dir * 0.05f : start + dir * 0.85f;
            obstructPos.y = start.y;
            ctx.PlayerTf.position = obstructPos;
            Physics.SyncTransforms();

            Vector3 prev = robot.transform.position;
            robot.Tick(dt);
            maxStep = Mathf.Max(maxStep, Vector3.Distance(prev, robot.transform.position));
        }

        float posDelta = Vector3.Distance(baselineEnd, robot.transform.position);
        VerificationAssert.That(
            posDelta < 0.01f
                && Mathf.Abs(robot.gaveWay - gaveWayBefore) < 0.0001f
                && robot.blockedSkips == skipsBefore
                && maxStep <= 0.05f,
            $"True noclip invariance broken (posDelta={posDelta:F4}, gaveWayDelta={robot.gaveWay - gaveWayBefore:F3}, skipsDelta={robot.blockedSkips - skipsBefore}, maxStep={maxStep:F3})."
        );

        yield return VerifyDockingWithPlayerInLane(ctx, baselineTicks, posDelta, gaveWayBefore, dt);
    }

    private static IEnumerator VerifyDockingWithPlayerInLane(
        RobotVerifyContext ctx,
        int baselineTicks,
        float posDelta,
        float gaveWayBefore,
        float dt
    )
    {
        RobotVac robot = ctx.Robot;
        robot.ParkPose(out Vector3 parkPos, out _);
        Vector3 exitPos = robot.ExitPoint;
        Vector3 laneMid = Vector3.Lerp(parkPos, exitPos, 0.5f);
        ctx.PlayerTf.position = laneMid;
        Physics.SyncTransforms();

        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.position = exitPos;
        robot.GoHome();
        int dockTicks = 0;
        while (!robot.Home && dockTicks < 900)
        {
            ctx.PlayerTf.position = laneMid;
            Physics.SyncTransforms();
            robot.Tick(dt);
            dockTicks++;
            if (dockTicks % 60 == 0)
            {
                yield return null;
            }
        }

        VerificationAssert.That(
            robot.Home,
            $"Robot failed to dock with player standing inside dock lane (mode={robot.mode}, ticks={dockTicks})."
        );
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_NOCLIP baselineTicks={0} crowdedTicks={0} posDelta={1:F5} dockTicksWithPlayer={2} gaveWay={3:F3}",
                baselineTicks,
                posDelta,
                dockTicks,
                robot.gaveWay - gaveWayBefore
            )
        );
    }

    private static IEnumerator RunFx024ShortestDirtScenario(
        RobotVerifyContext ctx,
        Vector3 start,
        Vector3 dir
    )
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for fx024 check.");

        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        try
        {
            int nearbyBlock = SetupFx024SeededDirt(
                ctx.Robot,
                grid1F,
                start,
                dir,
                out float chosenDist,
                out float distantDist
            );
            yield return RunFx024CleanLoop(ctx.Robot, grid1F, nearbyBlock, chosenDist, distantDist);
        }
        finally
        {
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
        }
    }

    private static int SetupFx024SeededDirt(
        RobotVac robot,
        DirtGrid grid1F,
        Vector3 start,
        Vector3 dir,
        out float chosenDist,
        out float distantDist
    )
    {
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();

        Vector3 robotPos = start + dir * 0.40f;
        Vector3 nearbyPos = start + dir * 0.12f;
        Vector3 distantPos = start + dir * 2.35f;

        Vector2 nearbyPlan = PlanSpace.FromUnity(nearbyPos);
        Vector2 distantPlan = PlanSpace.FromUnity(distantPos);
        SeedDirtBlockAtPlan(grid1F, nearbyPlan.x, nearbyPlan.y, 0.18f, out int nearbyBlock);
        SeedDirtBlockAtPlan(grid1F, distantPlan.x, distantPlan.y, 0.40f, out int distantBlock);
        VerificationAssert.That(
            nearbyBlock != distantBlock,
            "fx024 scenario requires distinct nearby and distant blocks."
        );

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(robotPos, Quaternion.LookRotation(dir, Vector3.up));
        robot.corners.Clear();
        robot.corner = 0;

        VerificationAssert.That(
            robot.PickTarget(0.08f),
            "PickTarget returned false on seeded 1F dirt."
        );
        VerificationAssert.That(
            RobotVacState.TryGetState(robot, out RobotRuntime state),
            "RobotRuntime missing after PickTarget."
        );

        chosenDist = Vector2.Distance(
            PlanSpace.FromUnity(robotPos),
            PlanSpace.FromUnity(robot.target)
        );
        float nearbyDist = Vector2.Distance(PlanSpace.FromUnity(robotPos), nearbyPlan);
        distantDist = Vector2.Distance(PlanSpace.FromUnity(robotPos), distantPlan);
        VerificationAssert.That(
            state.TargetBlockId == nearbyBlock,
            $"fx024 regression: PickTarget selected block {state.TargetBlockId} (dist={chosenDist:F3}m) instead of nearby block {nearbyBlock} (dist={nearbyDist:F3}m vs distant {distantBlock} at {distantDist:F3}m)."
        );
        return nearbyBlock;
    }

    private static IEnumerator RunFx024CleanLoop(
        RobotVac robot,
        DirtGrid grid1F,
        int nearbyBlock,
        float chosenDist,
        float distantDist
    )
    {
        const float dt = 1f / 60f;
        int bx = nearbyBlock % grid1F.BlocksW;
        int by = nearbyBlock / grid1F.BlocksW;
        int cleanTicks = 0;
        while (cleanTicks < 600)
        {
            robot.Tick(dt);
            cleanTicks++;
            if (grid1F.BlockMean(bx, by, out _, out _) < 0.08f)
            {
                break;
            }

            if (cleanTicks % 60 == 0)
            {
                yield return null;
            }
        }

        float remainingNearby = grid1F.BlockMean(bx, by, out _, out _);
        VerificationAssert.That(
            remainingNearby < 0.08f,
            $"fx024 nearby stain was not cleaned below 0.08 (remaining={remainingNearby:F3} after {cleanTicks} ticks)."
        );
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_FX024 chosenBlock={0} chosenDist={1:F3}m distantDist={2:F3}m cleanTicks={3} remaining={4:F3}",
                nearbyBlock,
                chosenDist,
                distantDist,
                cleanTicks,
                remainingNearby
            )
        );
    }

    private static IEnumerator WaitForCleanReturnDock(RobotVac robot)
    {
        robot.GoHome();
        const float dt = 1f / 60f;
        int dockTicks = 0;
        while (!robot.Home && dockTicks < 2400)
        {
            robot.Tick(dt);
            dockTicks++;
            if (dockTicks % 60 == 0)
            {
                yield return null;
            }
        }

        VerificationAssert.That(
            robot.Home,
            $"Robot did not cleanly return and dock after physical blocker removal (mode={robot.mode}, ticks={dockTicks})."
        );
    }

    private static List<RobotDrive.SkipObservation> RunTimedCleaningSkipLoop(
        RobotVac robot,
        int minSkipTick,
        int maxSkipTick,
        bool expectBlockedSkip,
        int skipsBefore,
        string scenarioName
    )
    {
        const float dt = 1f / 60f;
        var observations = new List<RobotDrive.SkipObservation>(2);
        int triggeredTick = 0;

        using (
            RobotDrive.ObserveSkips(obs =>
            {
                if (obs.Robot == robot)
                {
                    observations.Add(obs);
                }
            })
        )
        {
            for (int tickNum = 1; tickNum <= maxSkipTick + 10; tickNum++)
            {
                robot.Tick(dt);
                if (tickNum < minSkipTick)
                {
                    VerificationAssert.That(
                        observations.Count == 0 && robot.blockedSkips == skipsBefore,
                        $"{scenarioName} fired early on tick {tickNum} (minSkipTick={minSkipTick}, obs={observations.Count}, blockedSkips={robot.blockedSkips})."
                    );
                }

                if (observations.Count > 0)
                {
                    triggeredTick = tickNum;
                    break;
                }
            }
        }

        int expectedBlockedSkips = expectBlockedSkip ? skipsBefore + 1 : skipsBefore;
        VerificationAssert.That(
            triggeredTick >= minSkipTick
                && triggeredTick <= maxSkipTick
                && robot.blockedSkips == expectedBlockedSkips,
            $"{scenarioName} did not trigger at deadline (triggeredTick={triggeredTick}, expected={minSkipTick}..{maxSkipTick}, blockedSkips={robot.blockedSkips} vs {expectedBlockedSkips})."
        );
        return observations;
    }

    private static int CountTicksToReachDeadline(float deadlineSeconds, float dt)
    {
        float accumulated = 0f;
        int ticks = 0;
        while (accumulated < deadlineSeconds)
        {
            accumulated += dt;
            ticks++;
        }

        return ticks;
    }

    internal static void AssertDriveSkipObservation(
        DirtGrid grid,
        List<RobotDrive.SkipObservation> observations,
        int targetKey,
        bool expectBlockedSkip,
        string scenarioName
    )
    {
        VerificationAssert.That(
            observations.Count == 1,
            $"{scenarioName}: expected exactly 1 Drive skip observation, observed {observations.Count}."
        );
        RobotDrive.SkipObservation obs = observations[0];
        VerificationAssert.That(
            obs.BlockedSkip == expectBlockedSkip,
            $"{scenarioName}: expected BlockedSkip={expectBlockedSkip}, observed {obs.BlockedSkip}."
        );
        VerificationAssert.That(
            obs.DeltaCount == 1,
            $"{scenarioName}: expected exactly 1 newly added robot.skip entry at Drive boundary, observed deltaCount={obs.DeltaCount}."
        );
        Vector3 obsTarget = new(obs.Target.X, obs.Target.Y, obs.Target.Z);
        Vector3 obsPosition = new(obs.Position.X, obs.Position.Y, obs.Position.Z);
        VerificationAssert.That(
            TryComputeDirtBlockKey(grid, obsTarget, out int observedTargetKey)
                && observedTargetKey == targetKey,
            $"{scenarioName}: observed Drive target block {observedTargetKey} did not match expected target block {targetKey}."
        );
        VerificationAssert.That(
            TryComputeDirtBlockKey(grid, obsPosition, out int currentPosKey)
                && currentPosKey != targetKey,
            $"{scenarioName}: robot position block {currentPosKey} did not differ from target block {targetKey}."
        );
        VerificationAssert.That(
            obs.AddedKey == targetKey && obs.AddedKey != currentPosKey,
            $"{scenarioName}: Drive skip recorded block {obs.AddedKey} instead of target block {targetKey} (currentPos={currentPosKey})."
        );
        VerificationAssert.That(
            Mathf.Abs(obs.AddedExpiry - (obs.TimeSeconds + 60f)) <= 0.001f,
            $"{scenarioName}: target block {targetKey} expiry {obs.AddedExpiry:F4} did not match expected {obs.TimeSeconds + 60f:F4} within 0.001s."
        );
    }

    private static void SeedDirtBlockAtPlan(
        DirtGrid grid,
        float planX,
        float planY,
        float value,
        out int blockKey
    )
    {
        VerificationAssert.That(
            grid.CellOf(planX, planY, out int cx, out int cy),
            $"Plan point ({planX:F2},{planY:F2}) lies outside DirtGrid."
        );
        int bx = cx / DirtGrid.Block;
        int by = cy / DirtGrid.Block;
        blockKey = by * grid.BlocksW + bx;
        int x0 = bx * DirtGrid.Block;
        int y0 = by * DirtGrid.Block;
        int x1 = Math.Min(grid.w, x0 + DirtGrid.Block);
        int y1 = Math.Min(grid.h, y0 + DirtGrid.Block);
        for (int iy = y0; iy < y1; iy++)
        {
            for (int ix = x0; ix < x1; ix++)
            {
                grid.Set(ix, iy, value);
            }
        }
    }

    private static bool TryComputeDirtBlockKey(DirtGrid grid, Vector3 unityPos, out int key)
    {
        Vector2 plan = PlanSpace.FromUnity(unityPos);
        if (!grid.CellOf(plan.x, plan.y, out int cx, out int cy))
        {
            key = -1;
            return false;
        }

        key = cy / DirtGrid.Block * grid.BlocksW + cx / DirtGrid.Block;
        return true;
    }

    private static void ResetRobotSegment(
        RobotVac robot,
        RobotVac.Mode mode,
        Vector3 start,
        Vector3 goal,
        Vector3 dir
    )
    {
        robot.Park();
        robot.Unpark();
        robot.mode = mode;
        robot.transform.SetPositionAndRotation(start, Quaternion.LookRotation(dir, Vector3.up));
        robot.corners.Clear();
        robot.corners.Add(goal);
        robot.corner = 0;
        robot.yieldCool = 0f;
        robot.yieldRun = 0f;
        robot.waitT = 0f;
        robot.stuckT = 0f;
    }

    private static GameObject SpawnBlocker(string name, Vector3 position, Vector3 forward)
    {
        var go = new GameObject(name);
        go.layer = 0;
        go.transform.SetPositionAndRotation(
            position + Vector3.up * 0.4f,
            Quaternion.LookRotation(forward, Vector3.up)
        );
        BoxCollider box = go.AddComponent<BoxCollider>();
        box.size = new Vector3(1.2f, 0.8f, 0.25f);
        return go;
    }

    private static void DestroyBlockers(List<GameObject> blockers)
    {
        for (int i = 0; i < blockers.Count; i++)
        {
            if (blockers[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(blockers[i]);
            }
        }

        blockers.Clear();
    }

    private static void FindOpenInteriorSegment(
        ShopGame shop,
        RobotVac robot,
        out Vector3 start,
        out Vector3 goal,
        out Vector3 dir
    )
    {
        float floorY = PlanSpace.FloorY("1F");
        Vector3[] directions = [Vector3.forward, Vector3.back, Vector3.left, Vector3.right];
        float[] lengths = [2.6f, 2.4f];
        for (int lenIdx = 0; lenIdx < lengths.Length; lenIdx++)
        {
            float length = lengths[lenIdx];
            for (float y = 10.2f; y >= 1.4f; y -= 0.25f)
            {
                for (float x = 0.8f; x <= 5.2f; x += 0.25f)
                {
                    Vector3 probe = PlanSpace.ToUnity(x, y, floorY + 0.001f);
                    if (
                        !shop.ShopInteriorContains(probe + Vector3.up * 0.3f)
                        || !RobotClearance.TryFloorHeight(robot, probe, out float surfaceY)
                    )
                    {
                        continue;
                    }

                    probe.y = surfaceY;
                    for (int d = 0; d < directions.Length; d++)
                    {
                        Vector3 candidateDir = directions[d];
                        Vector3 candidateGoal = probe + candidateDir * length;
                        if (RobotClearance.CanRoll(robot, probe, candidateGoal, dockLane: false))
                        {
                            start = probe;
                            goal = candidateGoal;
                            dir = candidateDir;
                            return;
                        }
                    }
                }
            }
        }

        throw new InvalidOperationException(
            "Could not locate an open 1F interior segment for robot verification."
        );
    }

    private static float GridSum(DirtGrid grid)
    {
        float sum = 0f;
        for (int i = 0; i < grid.dirt.Length; i++)
        {
            sum += grid.dirt[i];
        }

        return sum;
    }
}
