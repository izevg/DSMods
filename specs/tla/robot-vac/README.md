# RobotVac navigation progress

Run TLC 1.8.0 from a scratch directory so the checkout stays clean. From the
repository root, with Java 21 and Specular Lite installed, run

```sh
work=$(mktemp -d)
cp specs/tla/robot-vac/RobotVacFsm.* "$work/"
cd "$work"
tool="$HOME/.agents/skills/specular-lite/scripts/tlc.py"
python3 -B "$tool" parse RobotVacFsm.tla --log parse.log
python3 -B "$tool" check RobotVacFsm.tla --config RobotVacFsm.cfg --log check.log --heap 1g --workers 1
```

With the standalone TLC distribution, the equivalent check in the same
directory is `java -Xmx1g -cp "$TLA2TOOLS_JAR" tlc2.TLC -workers 1 -config RobotVacFsm.cfg RobotVacFsm.tla`.

## What a state represents

Each initial state is a snapshot just after an interruption. TLC enumerates
all five modes and every combination of the pending flags, including stale
ones. It can start with a normal tick or an isolated drive call before the
next tick. This covers a mop, a blocked step, and a stage change during a
search without needing a specific schedule that caused the interruption.

| Model | Runtime |
| --- | --- |
| `floor`, `pick`, `detour`, `retry` | `DeferringForFloorBuild`, `DeferringForDirtRoute`, `DeferringForDetour`, `ReturnPath.Pending` |
| `job` | `RouteKind` when `HasPendingRoute` is true, otherwise `None` |
| `target`, `dirt` | Valid block ID and its eligibility under the current threshold. `Other` means only another block qualifies. |
| `StepBuild` | `StepPendingBuild`, including source removal and reversion to the published stage |
| `Resume`, `Pick`, `ContinueDetour` | Tick prefix, dirt selection and detour continuation |
| `Repath`, `TryRetry` | Return planning and a due retry |
| `Standalone`, `Drive`, `DriveCleaning` | Drive entry, movement, obstruction deadlines, skip and arrival |

## Bounds and assumptions

A step represents a granted turn. The scheduler eventually grants turns,
time advances, and the floor and dirt inputs settle after the interruption.
Builds use up to two grants. A pending route represents the remaining
search until its next result. The model collapses travel, timer intervals,
retreat and brush dwell to their outcomes. It assumes a normal unscripted
robot with a dock, and an eligible start for a docked pick. `blocked` models
a persistent obstruction. A due retry counts as progress when no path exists.
An unobstructed return assumes a reachable exit and a present floor source.

The checks cover flag ownership, decreasing build work, eventual publication
or cancellation, leaving cleaning when no dirt qualifies, return progress
and deadlock. The shipping-reference tests in `RobotPendingNavigationTests`
exercise the real planner, frame budget, clearance margin and movement.
