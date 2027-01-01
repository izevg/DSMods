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
    private static IEnumerator RunM8IncrementalColdBuildScenario(
        RobotVerifyContext ctx,
        Vector3 start
    )
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for M8 check.");
        float[] savedDirt = (float[])grid1F!.dirt.Clone();

        try
        {
            int skipsBefore = PrepareM8ColdBuildState(ctx.Robot, grid1F, start);
            yield return StepM8IncrementalBuildAndVerify(ctx.Robot, skipsBefore);
        }
        finally
        {
            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static int PrepareM8ColdBuildState(RobotVac robot, DirtGrid grid1F, Vector3 start)
    {
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();
        Vector2 startPlan = PlanSpace.FromUnity(start);
        SeedDirtBlockAtPlan(grid1F, startPlan.x, startPlan.y, 0.40f, out _);

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(start, Quaternion.identity);
        int skipsBefore = robot.blockedSkips;
        RobotFloorMap.InvalidateAll();
        return skipsBefore;
    }

    private static IEnumerator StepM8IncrementalBuildAndVerify(RobotVac robot, int skipsBefore)
    {
        var stepTimes = new List<double>(64);
        double totalMs = 0.0;
        RobotFloorGrid? completedGrid = null;
        int lastSliceCounter = RobotFloorStaticBuilder.SliceCounter;

        // Frame 0: invoke real RobotVac.Tick on a cold invalidated cache so PickTarget starts
        // the incremental build and Tick's automatic GoHome fallback is cleanly deferred.
        robot.corners.Clear();
        robot.corner = 0;
        double initSliceMs = MeasureSlice(ref lastSliceCounter, () => robot.Tick(1f / 60f));
        stepTimes.Add(initSliceMs);
        totalMs += initSliceMs;

        bool observedPending = RobotFloorMap.IsFloorBuildPending(robot);
        bool deferredCleanly =
            observedPending
            && robot.mode == RobotVac.Mode.Cleaning
            && robot.blockedSkips == skipsBefore
            && RobotVacState.GetOrCreateState(robot).DeferringForFloorBuild;
        yield return null;

        for (int frame = 1; frame < 180; frame++)
        {
            RobotFloorGrid? grid = null;
            bool ready = false;
            double sliceMs = MeasureSlice(
                ref lastSliceCounter,
                () =>
                    ready = RobotFloorMap.TryGetGrid(
                        robot,
                        out grid,
                        out _,
                        allowSync: false,
                        refreshDynamic: false
                    )
            );
            stepTimes.Add(sliceMs);
            totalMs += sliceMs;

            if (ready && grid != null)
            {
                completedGrid = grid;
                break;
            }

            yield return null;
        }

        AssertM8Results(robot, completedGrid, stepTimes, totalMs, observedPending, deferredCleanly);
    }

    private static double MeasureSlice(ref int lastSliceCounter, Action step)
    {
        long t0 = Stopwatch.GetTimestamp();
        step();
        double callMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        double sliceMs =
            RobotFloorStaticBuilder.SliceCounter != lastSliceCounter
                ? Math.Max(callMs, RobotFloorStaticBuilder.LastSliceMs)
                : callMs;
        lastSliceCounter = RobotFloorStaticBuilder.SliceCounter;
        return sliceMs;
    }

    private static void AssertM8Results(
        RobotVac robot,
        RobotFloorGrid? completedGrid,
        List<double> stepTimes,
        double totalMs,
        bool observedPending,
        bool deferredCleanly
    )
    {
        int steps = stepTimes.Count;
        double firstMs = steps > 0 ? stepTimes[0] : 0.0;
        double lastMs = steps > 0 ? stepTimes[steps - 1] : 0.0;
        double[] sorted = stepTimes.ToArray();
        Array.Sort(sorted);
        double maxStepMs = sorted.Length > 0 ? sorted[sorted.Length - 1] : 0.0;
        int p95Index =
            sorted.Length > 0 ? Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95)) : 0;
        double p95Ms = sorted.Length > 0 ? sorted[p95Index] : 0.0;

        VerificationAssert.That(
            completedGrid != null && steps >= 2 && observedPending && deferredCleanly,
            $"M8 regression: incremental build did not defer/publish across frames (completed={completedGrid != null}, steps={steps}, pending={observedPending}, deferred={deferredCleanly})."
        );
        VerificationAssert.That(
            p95Ms < 2.0,
            $"R2-4 regression: cold incremental build p95 reached the 2.0ms budget limit (p95Ms={p95Ms:F3}ms, firstMs={firstMs:F3}ms, lastMs={lastMs:F3}ms, maxStepMs={maxStepMs:F3}ms, steps={steps}, totalMs={totalMs:F3}ms)."
        );
        VerificationAssert.That(
            robot.PickTarget(0.08f),
            "M8 regression: PickTarget failed immediately after incremental build published."
        );

        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_M8 steps={0} firstMs={1:F3} lastMs={2:F3} p95Ms={3:F3} maxStepMs={4:F3} totalMs={5:F3} deferredCleanly=True pickedAfterPublish=True",
                steps,
                firstMs,
                lastMs,
                p95Ms,
                maxStepMs,
                totalMs
            )
        );
    }

    private static IEnumerator RunR3_1TwoFloorSharedBudgetScenario(RobotVerifyContext ctx)
    {
        int savedStage = ctx.Shop.state.stage;
        if (savedStage != 2)
        {
            ctx.Shop.ApplyStage(2);
            yield return null;
        }

        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        DirtGrid? grid2F = ctx.Clean.Grid("2F");
        VerificationAssert.That(
            grid1F != null && grid2F != null,
            "1F or 2F DirtGrid missing for R3-1 two-floor shared budget check."
        );
        var scope = new TwoFloorScenarioScope(
            ctx,
            savedStage,
            (float[])grid1F!.dirt.Clone(),
            (float[])grid2F!.dirt.Clone()
        );
        try
        {
            if (scope.Robot2F == null)
            {
                scope.SpawnTemp2F(SpawnTemp2FDock(ctx));
                Physics.SyncTransforms();
                yield return null;
                yield return null;
                scope.BindTempRobot2F();
            }

            VerificationAssert.That(
                scope.Robot2F != null,
                "R3-1 setup could not obtain 2F RobotVac instance."
            );
            yield return RunR3_1SingleExpansionCheck(
                ctx,
                ctx.Robot,
                scope.Robot2F!,
                targetStage: 3,
                clearCornersBeforeExpansion: false
            );
            yield return RunR3_1SingleExpansionCheck(
                ctx,
                ctx.Robot,
                scope.Robot2F!,
                targetStage: 4,
                clearCornersBeforeExpansion: true
            );
        }
        finally
        {
            scope.Restore();
        }
    }

    private sealed class TwoFloorScenarioScope(
        RobotVerifyContext ctx,
        int savedStage,
        float[] savedDirt1F,
        float[] savedDirt2F
    )
    {
        private DepthFixture? _tempDock2F;
        private RobotVac? _tempRobot2F;

        internal RobotVac? Robot2F { get; private set; } = FindRobotOnLevel(ctx.Clean, "2F");

        internal void SpawnTemp2F(DepthFixture dock2F) => _tempDock2F = dock2F;

        internal void BindTempRobot2F()
        {
            _tempRobot2F = ctx.Clean.robots.Find(r => r != null && r.dock == _tempDock2F);
            Robot2F = _tempRobot2F;
        }

        internal void Restore()
        {
            ctx.Robot.Park();
            Robot2F?.Park();
            if (_tempRobot2F != null)
            {
                ctx.Clean.robots.Remove(_tempRobot2F);
                UnityEngine.Object.Destroy(_tempRobot2F.gameObject);
            }

            if (_tempDock2F != null)
            {
                ctx.Depth.fixtures.all.Remove(_tempDock2F);
                UnityEngine.Object.Destroy(_tempDock2F.gameObject);
            }

            if (ctx.Shop.state.stage != savedStage)
            {
                ctx.Shop.ApplyStage(savedStage);
            }

            RestoreDirtGrid(ctx.Clean.Grid("1F"), savedDirt1F);
            RestoreDirtGrid(ctx.Clean.Grid("2F"), savedDirt2F);
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static DepthFixture SpawnTemp2FDock(RobotVerifyContext ctx)
    {
        PlanPose pose2F = FindValid2FDockPose(ctx.Depth, ctx.Dock);
        DepthFixture? dock2F = ctx.Depth.fixtures.Spawn(
            ctx.Dock.def,
            pose2F,
            "__verify_r3_1_2f",
            null
        );
        VerificationAssert.That(
            dock2F != null,
            "R3-1 setup failed to spawn temporary 2F robot dock."
        );
        return dock2F!;
    }

    private static RobotVac? FindRobotOnLevel(CleanSystem clean, string level)
    {
        for (int i = 0; i < clean.robots.Count; i++)
        {
            RobotVac robot = clean.robots[i];
            if (
                robot != null
                && robot.dock != null
                && string.Equals(robot.Level, level, StringComparison.Ordinal)
            )
            {
                return robot;
            }
        }

        return null;
    }

    private static void RestoreDirtGrid(DirtGrid? grid, float[] savedDirt)
    {
        if (grid == null)
        {
            return;
        }

        int count = Math.Min(grid.dirt.Length, savedDirt.Length);
        Array.Copy(savedDirt, grid.dirt, count);
        grid.version++;
    }

    private static IEnumerator RunR3_1SingleExpansionCheck(
        RobotVerifyContext ctx,
        RobotVac robot1F,
        RobotVac robot2F,
        int targetStage,
        bool clearCornersBeforeExpansion
    )
    {
        RobotFloorMap.InvalidateAll();
        RobotFloorMap.WarmAllFloors(ctx.Clean);
        StartRobotCleaningOnFloor(ctx.Clean, robot1F);
        StartRobotCleaningOnFloor(ctx.Clean, robot2F);

        if (clearCornersBeforeExpansion)
        {
            robot1F.corners.Clear();
            robot1F.corner = 0;
            robot2F.corners.Clear();
            robot2F.corner = 0;
        }

        var tracker = new TwoFloorExpansionTracker();
        int frames = 0;
        bool prematureReturn = false;

        using (RobotFloorStaticBuilder.ObserveSlices(tracker.Record))
        {
            ctx.Shop.ApplyStage(targetStage);
            for (; frames < 300; frames++)
            {
                yield return null;
                if (
                    HasPrematureCleanReturn(ctx.Clean, robot1F)
                    || HasPrematureCleanReturn(ctx.Clean, robot2F)
                )
                {
                    prematureReturn = true;
                }

                if (
                    frames > 4
                    && tracker.Published1F
                    && tracker.Published2F
                    && !RobotFloorMap.IsFloorBuildPending(robot1F)
                    && !RobotFloorMap.IsFloorBuildPending(robot2F)
                )
                {
                    break;
                }
            }
        }

        AssertR3_1ExpansionResults(targetStage, frames, robot1F, robot2F, tracker, prematureReturn);
    }

    private static void StartRobotCleaningOnFloor(CleanSystem clean, RobotVac robot)
    {
        DirtGrid? grid = clean.Grid(robot.Level);
        VerificationAssert.That(grid != null, $"R3-1 DirtGrid missing on {robot.Level}.");
        Array.Clear(grid!.dirt, 0, grid.dirt.Length);
        robot.Park();
        robot.skip.Clear();

        Vector2 aheadPlan = PlanSpace.FromUnity(robot.ExitPoint + robot.transform.forward * 1.1f);
        grid.Add(aheadPlan.x, aheadPlan.y, 0.85f, 0.55f);
        Vector2 exitPlan = PlanSpace.FromUnity(robot.ExitPoint);
        grid.Add(exitPlan.x, exitPlan.y, 0.65f, 0.42f);

        string? toggleMsg = robot.Toggle();
        VerificationAssert.That(
            string.IsNullOrEmpty(toggleMsg),
            $"R3-1 setup failed to start {robot.Level} robot: {toggleMsg}"
        );

        for (int tick = 0; tick < 360 && robot.mode == RobotVac.Mode.Leaving; tick++)
        {
            robot.Tick(1f / 60f);
        }

        VerificationAssert.That(
            robot.mode == RobotVac.Mode.Cleaning,
            $"R3-1 setup expected {robot.Level} robot in Cleaning, observed {robot.mode}."
        );
    }

    private static bool HasPrematureCleanReturn(CleanSystem clean, RobotVac robot)
    {
        DirtGrid? grid = clean.Grid(robot.Level);
        if (grid == null || grid.MaxBlock < 0.18f)
        {
            return false;
        }

        return RobotFloorMap.IsFloorBuildPending(robot) && robot.mode != RobotVac.Mode.Cleaning;
    }

    private static void AssertR3_1ExpansionResults(
        int targetStage,
        int frames,
        RobotVac robot1F,
        RobotVac robot2F,
        TwoFloorExpansionTracker tracker,
        bool prematureReturn
    )
    {
        TwoFloorExpansionSummary summary = tracker.Summarize();
        VerificationAssert.That(
            tracker.Published1F && tracker.Published2F,
            $"R3-1 stage {targetStage} regression: both floors did not publish (pub1F={tracker.Published1F}, pub2F={tracker.Published2F}, frames={frames}, slices1F={tracker.Slices1F}, slices2F={tracker.Slices2F})."
        );
        VerificationAssert.That(
            !prematureReturn
                && robot1F.mode == RobotVac.Mode.Cleaning
                && robot2F.mode == RobotVac.Mode.Cleaning,
            $"R3-1 stage {targetStage} regression: robot left Cleaning during concurrent rebuild (prematureReturn={prematureReturn}, mode1F={robot1F.mode}, mode2F={robot2F.mode})."
        );
        VerificationAssert.That(
            summary.Interleaved && summary.OverlapFrames >= 2,
            $"R3-1 stage {targetStage} regression: floors did not share overlapping frames fairly (overlapFrames={summary.OverlapFrames}, slices1FBeforeFirstPub={tracker.Slices1FBeforeFirstPublish}, slices2FBeforeFirstPub={tracker.Slices2FBeforeFirstPublish})."
        );
        int allowedOverTwoMs = Math.Max(2, summary.OverlapFrames / 10);
        VerificationAssert.That(
            summary.MedianOverlapMs < 1.65
                && summary.P95OverlapMs < 2.0
                && summary.OverTwoMsOverlap <= allowedOverTwoMs,
            $"R3-1 stage {targetStage} regression: combined two-floor rebuild exceeded the overlap budget (over2ms={summary.OverTwoMsOverlap}/{summary.OverlapFrames}, allowedOver2ms={allowedOverTwoMs}, medianMs={summary.MedianOverlapMs:F3}, p95Ms={summary.P95OverlapMs:F3}, maxOverlapMs={summary.MaxOverlapMs:F3}, maxAllMs={summary.MaxAllMs:F3})."
        );

        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_R3_1 stage={0} frames={1} slices1F={2} slices2F={3} overlapFrames={4} over2ms={5} medianMs={6:F3} p95Ms={7:F3} maxOverlapMs={8:F3} maxAllMs={9:F3} interleaved={10} published=True prematureReturn=False",
                targetStage,
                frames,
                tracker.Slices1F,
                tracker.Slices2F,
                summary.OverlapFrames,
                summary.OverTwoMsOverlap,
                summary.MedianOverlapMs,
                summary.P95OverlapMs,
                summary.MaxOverlapMs,
                summary.MaxAllMs,
                summary.Interleaved
            )
        );
    }

    private sealed class TwoFloorExpansionTracker
    {
        private readonly Dictionary<int, double> _frameTotals = new(256);

        internal int Slices1F { get; private set; }

        internal int Slices2F { get; private set; }

        internal int First1FFrame { get; private set; } = int.MaxValue;

        internal int First2FFrame { get; private set; } = int.MaxValue;

        internal int Publish1FFrame { get; private set; } = -1;

        internal int Publish2FFrame { get; private set; } = -1;

        internal bool Published1F => Publish1FFrame >= 0;

        internal bool Published2F => Publish2FFrame >= 0;

        internal int Slices1FBeforeFirstPublish { get; private set; }

        internal int Slices2FBeforeFirstPublish { get; private set; }

        internal void Record(RobotFloorStaticBuilder.SliceObservation obs)
        {
            _frameTotals[obs.Frame] =
                (_frameTotals.TryGetValue(obs.Frame, out double existing) ? existing : 0.0)
                + obs.ElapsedMs;

            bool beforeAnyPublish = !Published1F && !Published2F;
            if (string.Equals(obs.Level, "1F", StringComparison.Ordinal))
            {
                Slices1F++;
                if (obs.Frame < First1FFrame)
                {
                    First1FFrame = obs.Frame;
                }

                if (beforeAnyPublish)
                {
                    Slices1FBeforeFirstPublish++;
                }

                if (obs.Completed && Publish1FFrame < 0)
                {
                    Publish1FFrame = obs.Frame;
                }
            }
            else if (string.Equals(obs.Level, "2F", StringComparison.Ordinal))
            {
                Slices2F++;
                if (obs.Frame < First2FFrame)
                {
                    First2FFrame = obs.Frame;
                }

                if (beforeAnyPublish)
                {
                    Slices2FBeforeFirstPublish++;
                }

                if (obs.Completed && Publish2FFrame < 0)
                {
                    Publish2FFrame = obs.Frame;
                }
            }
        }

        internal TwoFloorExpansionSummary Summarize()
        {
            int overlapStart = Math.Max(First1FFrame, First2FFrame);
            int overlapEnd = Math.Min(Publish1FFrame, Publish2FFrame);
            var overlapTimes = new List<double>(_frameTotals.Count);
            double maxAllMs = 0.0;
            int overTwoMsOverlap = 0;

            foreach (KeyValuePair<int, double> pair in _frameTotals)
            {
                if (pair.Value > maxAllMs)
                {
                    maxAllMs = pair.Value;
                }

                if (
                    overlapEnd >= overlapStart
                    && pair.Key >= overlapStart
                    && pair.Key <= overlapEnd
                )
                {
                    overlapTimes.Add(pair.Value);
                    if (pair.Value >= 2.0)
                    {
                        overTwoMsOverlap++;
                    }
                }
            }

            overlapTimes.Sort();
            int count = overlapTimes.Count;
            double medianMs =
                count == 0 ? 0.0
                : (count & 1) == 1 ? overlapTimes[count / 2]
                : (overlapTimes[count / 2 - 1] + overlapTimes[count / 2]) * 0.5;
            double p95Ms = count > 0 ? overlapTimes[Math.Min(count - 1, (int)(count * 0.95))] : 0.0;
            double maxOverlapMs = count > 0 ? overlapTimes[count - 1] : 0.0;
            bool interleaved = Slices1FBeforeFirstPublish > 0 && Slices2FBeforeFirstPublish > 0;
            return new TwoFloorExpansionSummary(
                count,
                overTwoMsOverlap,
                medianMs,
                p95Ms,
                maxOverlapMs,
                maxAllMs,
                interleaved
            );
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct TwoFloorExpansionSummary(
        int overlapFrames,
        int overTwoMsOverlap,
        double medianOverlapMs,
        double p95OverlapMs,
        double maxOverlapMs,
        double maxAllMs,
        bool interleaved
    )
    {
        internal int OverlapFrames { get; } = overlapFrames;

        internal int OverTwoMsOverlap { get; } = overTwoMsOverlap;

        internal double MedianOverlapMs { get; } = medianOverlapMs;

        internal double P95OverlapMs { get; } = p95OverlapMs;

        internal double MaxOverlapMs { get; } = maxOverlapMs;

        internal double MaxAllMs { get; } = maxAllMs;

        internal bool Interleaved { get; } = interleaved;
    }

    private static IEnumerator RunR2_3ToggleDuringRebuildScenario(
        RobotVerifyContext ctx,
        Vector3 start
    )
    {
        DirtGrid? grid1F = ctx.Clean.Grid("1F");
        VerificationAssert.That(grid1F != null, "1F DirtGrid missing for R2-3 check.");
        float[] savedDirt = (float[])grid1F!.dirt.Clone();
        int savedStage = ctx.Shop.state.stage;
        try
        {
            yield return VerifyR2_3DirectionADockedStart(ctx, grid1F, start);
            yield return VerifyR2_3DirectionBCleaningReturn(ctx, grid1F, start);
        }
        finally
        {
            if (ctx.Shop.state.stage != savedStage)
            {
                ctx.Shop.ApplyStage(savedStage);
            }

            Array.Copy(savedDirt, grid1F.dirt, savedDirt.Length);
            grid1F.version++;
            ctx.Robot.Park();
            RobotFloorMap.InvalidateAll();
            RobotFloorMap.WarmAllFloors(ctx.Clean);
        }
    }

    private static IEnumerator VerifyR2_3DirectionADockedStart(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        Vector3 start
    )
    {
        RobotVac robot = ctx.Robot;
        if (ctx.Shop.state.stage != 2)
        {
            ctx.Shop.ApplyStage(2);
            yield return null;
        }

        RobotFloorMap.WarmAllFloors(ctx.Clean);
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();
        Vector2 startPlan = PlanSpace.FromUnity(start);
        SeedDirtBlockAtPlan(grid1F, startPlan.x, startPlan.y, 0.14f, out _);

        robot.Park();
        robot.charge = 5f;
        ctx.Shop.ApplyStage(3);
        yield return null;

        string? toggleMsg = robot.Toggle();
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        VerificationAssert.That(
            string.IsNullOrEmpty(toggleMsg) && state.ManualStartPending,
            $"R2-3A setup/regression: Toggle while Docked during stage 2->3 rebuild failed to queue manual start (msg={toggleMsg ?? "<null>"}, pending={state.ManualStartPending}, mode={robot.mode})."
        );

        for (int frame = 0; frame < 180 && robot.mode == RobotVac.Mode.Docked; frame++)
        {
            robot.Tick(1f / 60f);
            yield return null;
        }

        VerificationAssert.That(
            robot.mode is RobotVac.Mode.Leaving or RobotVac.Mode.Cleaning,
            $"R2-3A regression: robot stayed {robot.mode} after stage 2->3 rebuild finished without replaying manual start."
        );
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_R2_3A replayedMode={0} dirt=0.14",
                robot.mode
            )
        );
    }

    private static IEnumerator VerifyR2_3DirectionBCleaningReturn(
        RobotVerifyContext ctx,
        DirtGrid grid1F,
        Vector3 start
    )
    {
        RobotVac robot = ctx.Robot;
        Array.Clear(grid1F.dirt, 0, grid1F.dirt.Length);
        robot.skip.Clear();
        Vector2 startPlan = PlanSpace.FromUnity(start);
        SeedDirtBlockAtPlan(grid1F, startPlan.x, startPlan.y, 0.40f, out _);

        robot.Park();
        robot.Unpark();
        robot.mode = RobotVac.Mode.Cleaning;
        robot.transform.SetPositionAndRotation(start, Quaternion.identity);
        robot.corners.Clear();
        robot.corner = 0;
        RobotFloorMap.InvalidateAll();

        robot.Tick(1f / 60f);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        VerificationAssert.That(
            robot.mode == RobotVac.Mode.Cleaning && state.DeferringForFloorBuild,
            $"R2-3B setup expected Cleaning with pending rebuild pick (mode={robot.mode}, defer={state.DeferringForFloorBuild})."
        );

        _ = robot.Toggle();
        VerificationAssert.That(
            robot.mode is RobotVac.Mode.Returning or RobotVac.Mode.Docking
                && !state.DeferringForFloorBuild,
            $"R2-3B regression: manual Toggle return during pending rebuild was swallowed (mode={robot.mode}, defer={state.DeferringForFloorBuild})."
        );

        for (int frame = 0; frame < 180; frame++)
        {
            robot.Tick(1f / 60f);
            VerificationAssert.That(
                robot.mode != RobotVac.Mode.Cleaning,
                $"R2-3B regression: robot resumed Cleaning on frame {frame} after manual Toggle return."
            );
            if (!RobotFloorMap.IsFloorBuildPending(robot) && frame >= 3)
            {
                break;
            }

            yield return null;
        }

        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] ROBOT_R2_3B returnModeAfterPublish={0}",
                robot.mode
            )
        );
    }
}
