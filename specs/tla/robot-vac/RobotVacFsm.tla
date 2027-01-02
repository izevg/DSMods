---------------------------- MODULE RobotVacFsm ----------------------------
EXTENDS Naturals

\* A tick is a scheduling opportunity with positive dt. Search and grid
\* counters count remaining grants, not elapsed frames or Unity substeps.
VARIABLES s, event
vars == <<s, event>>
Modes == {"Docked", "Leaving", "Cleaning", "Returning", "Docking"}
Kinds == {"None", "Cleaning", "Detour", "Returning"}
Dirt == {"Target", "Other", "Clean", "Missing"}
Build == {"TwoSlices", "LastSlice", "Reverted", "Ready"}
State == [mode : Modes, floor : BOOLEAN, pick : BOOLEAN, detour : BOOLEAN,
          job : Kinds, retry : BOOLEAN, build : Build, dirt : Dirt,
          target : BOOLEAN, blocked : BOOLEAN, attempted : BOOLEAN]
Init == /\ s \in State
        /\ event \in {"Initial", "DriveOnly"}

HasPendingRoute(x) == x.job # "None"
DetourPending(x) == x.detour \/ x.job = "Detour"
Pending(x) == x.floor \/ x.pick \/ DetourPending(x) \/ HasPendingRoute(x) \/ x.retry
DirtRemaining(x) == x.dirt \in {"Target", "Other"}
BuildPending(x) == x.build # "Ready"
Cancel(x) == [x EXCEPT !.floor = FALSE, !.job = "None", !.detour = FALSE, !.pick = FALSE]

\* StepPendingBuild, TryGetGrid and GetOrBuild. Missing source evicts
\* the level. Reversion discards the obsolete job and its budget claim.
StepBuild(x) ==
    [x EXCEPT !.build = IF @ = "TwoSlices" /\ x.dirt # "Missing"
                         THEN "LastSlice" ELSE "Ready"]

\* RobotReturn.Repath / TryRetry. A successful return may take a second
\* grant. A blocked exit schedules another deadline, it never signals arrival.
Repath(x) ==
    LET y == [Cancel(x) EXCEPT !.mode = "Returning", !.target = FALSE,
                               !.floor = FALSE, !.retry = TRUE]
    IN IF BuildPending(x) \/ x.dirt = "Missing" THEN y
       ELSE IF x.job # "Returning" THEN [y EXCEPT !.job = "Returning"]
       ELSE [y EXCEPT !.retry = FALSE]

\* PickTarget, its deferred continuation and GoHome on a miss.
Pick(x) ==
    IF BuildPending(x) THEN [Cancel(x) EXCEPT !.floor = TRUE]
    ELSE IF ~DirtRemaining(x) THEN
        IF x.mode = "Docked" THEN Cancel(x) ELSE Repath(Cancel(x))
    ELSE IF x.job # "Cleaning" THEN
        [Cancel(x) EXCEPT !.job = "Cleaning", !.pick = TRUE]
    ELSE [Cancel(x) EXCEPT !.mode = IF x.mode = "Docked" THEN "Leaving" ELSE "Cleaning",
                           !.target = TRUE, !.dirt = "Target", !.attempted = FALSE]

\* A dirt target represents a valid ID whose current block mean meets
\* CurrentMinDirt. Other includes sub-threshold residue with dirt elsewhere.
ContinueDetour(x) ==
    IF ~x.target \/ x.dirt # "Target"
    THEN Pick([Cancel(x) EXCEPT !.target = FALSE])
    ELSE IF x.job # "Detour"
         THEN [x EXCEPT !.job = "Detour", !.detour = FALSE]
         ELSE Cancel(x)

TryRetry(x) ==
    LET y == IF x.floor \/ x.pick \/ DetourPending(x) THEN Cancel(x) ELSE x
    IN IF y.retry \/ HasPendingRoute(y) THEN Repath(y) ELSE y

Resume(x) ==
    LET y == [x EXCEPT !.retry = FALSE]
    IN IF BuildPending(x) THEN x
       ELSE IF x.mode = "Returning" THEN TryRetry(x)
       ELSE IF x.mode \in {"Leaving", "Docking"} THEN Cancel(y)
       ELSE IF x.floor \/ x.pick THEN Pick([y EXCEPT !.floor = FALSE])
       ELSE IF DetourPending(x) /\ x.mode = "Cleaning" THEN ContinueDetour(y)
       ELSE IF HasPendingRoute(x) \/ DetourPending(x)
            THEN IF x.mode = "Docked" THEN Cancel(y) ELSE Pick(y)
            ELSE y

\* An obstructed cleaning path gets one transient detour before the
\* blocked/stall deadline. A skipped block is no longer eligible this run.
\* A live clear path advances to the next pick after wiping its last block.
DriveCleaning(x) ==
    IF x.blocked /\ x.target /\ ~x.attempted /\ x.dirt = "Target"
    THEN <<[x EXCEPT !.job = "Detour", !.attempted = TRUE], "Detouring">>
    ELSE IF x.dirt = "Other" \/ (~x.target /\ x.dirt = "Target")
         THEN <<Pick(x), "Reselect">>
         ELSE LET nextDirt == IF x.dirt = "Missing" THEN "Missing" ELSE "Clean"
              IN <<Pick([x EXCEPT !.dirt = nextDirt, !.target = FALSE]),
                   IF x.blocked THEN "Skip" ELSE "Arrive">>

Drive(x) ==
    IF Pending(x) \/ BuildPending(x) THEN <<x, "Waiting">>
    ELSE CASE x.mode = "Docked" -> <<x, "Parked">>
           [] x.mode = "Leaving" -> <<Pick([x EXCEPT !.mode = "Cleaning"]), "Exit">>
           [] x.mode = "Cleaning" -> DriveCleaning(x)
           [] OTHER ->
              IF x.blocked
              THEN <<[Cancel(x) EXCEPT !.mode = "Returning", !.retry = TRUE], "Obstruction">>
              ELSE IF x.mode = "Returning" THEN <<[x EXCEPT !.mode = "Docking"], "Exit">>
                   ELSE <<[x EXCEPT !.mode = "Docked"], "Parked">>

\* Advance outside the prefix can service a build or reclaim a job. An
\* owned continuation waits for the next full tick. Never move on stale corners.
Standalone(x) ==
    LET y == StepBuild(x)
    IN IF y.floor \/ y.pick \/ DetourPending(y) \/ y.retry \/ BuildPending(y)
       THEN y
       ELSE IF HasPendingRoute(y) THEN Resume(y) ELSE Drive(y)[1]

\* ResumeNavigation and Drive share one per-frame build allowance.
\* Retry denotes an actual replan, including the no-grid backoff path.
Tick(x) ==
    LET y == Resume(StepBuild(x))
    IN IF x.mode = "Returning" /\ x.retry /\ ~BuildPending(y) /\ y.retry
       THEN <<y, "Retry">>
       ELSE Drive(y)

\* Each possible interrupt (mop, nudge, build, invalid target, stale flags)
\* is an initial state. After that cut the environment settles. Real ticks
\* may stutter between grants, so only a fair sequence of grants is required.
Next == LET result == IF event = "DriveOnly" THEN <<Standalone(s), "Initial">> ELSE Tick(s)
        IN /\ s' = result[1]
           /\ event' = result[2]
Spec == Init /\ [][Next]_vars /\ WF_vars(Next)

TypeOK == s \in State
NoOrphanedPendingFlag ==
    event \notin {"Initial", "DriveOnly"} /\ ~BuildPending(s) =>
        /\ (s.retry => s.mode = "Returning")
        /\ (s.floor \/ s.pick => s.mode \in {"Cleaning", "Docked"})
        /\ (DetourPending(s) => s.mode = "Cleaning" /\ s.target /\ s.dirt = "Target")
        /\ (s.job = "Cleaning" => s.pick)
        /\ (s.job = "Returning" => s.retry)

Rank(x) == CASE x.build = "Ready" -> 0 [] x.build = "TwoSlices" -> 2 [] OTHER -> 1
PendingBuildAlwaysAdvances == [][BuildPending(s) => Rank(s') < Rank(s)]_vars
BuildEventuallyFinishes == BuildPending(s) ~> ~BuildPending(s)
CleaningWithNoDirtEventuallyReturns ==
    (s.mode = "Cleaning" /\ ~DirtRemaining(s)) ~> (s.mode \in {"Returning", "Docking", "Docked"})
UnobstructedReturnReachesDock ==
    (s.mode = "Returning" /\ ~s.blocked /\ s.dirt # "Missing") ~>
        (s.mode \in {"Docking", "Docked"})
NoDeadlock == (event \in {"DriveOnly", "Initial", "Waiting", "Detouring"}) ~>
              (event \in {"Parked", "Exit", "Skip", "Arrive", "Reselect", "Obstruction", "Retry"})
=============================================================================
