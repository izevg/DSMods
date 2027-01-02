using System;
using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public enum RouteStatus
{
    Pending,
    Found,
    NoRoute,
}

public static partial class RobotRoutePlanner
{
    public sealed class RouteJob
    {
        private readonly RobotFloorGrid _grid;
        private readonly int _revision;
        private readonly int _epoch;
        private readonly RobotRouteSearchBuffer _buffer;
        private readonly Vector2 _start;
        private readonly List<Vector2> _waypoints = new();
        private readonly int _goalX = -1;
        private readonly int _goalY = -1;
        private readonly int _goalCell = -1;
        private readonly Vector2 _goalPoint;
        private readonly DirtGoals? _dirt;
        private readonly int _startCell = -1;
        private readonly float _startPriority;
        private bool _searchStarted;
        private RouteSmoother? _smoother;
        private RouteStatus _status;
        private int _bestCell = -1;
        private float _bestDistance = float.PositiveInfinity;
        private int _bestBlock = int.MaxValue;
        private float _bestCoverage = -1f;

        public RouteJob(
            RobotFloorGrid grid,
            RobotRouteSearchBuffer buffer,
            Vector2 start,
            Vector2 goal,
            float startSnapRadius,
            float goalSnapRadius
        )
            : this(grid, buffer, start)
        {
            if (
                !grid.TryFindReachableWalkable(start, startSnapRadius, out int x, out int y)
                || !grid.TryFindNearestWalkable(goal, goalSnapRadius, out _goalX, out _goalY)
            )
            {
                _status = RouteStatus.NoRoute;
                return;
            }

            _goalCell = grid.Index(_goalX, _goalY);
            _goalPoint = grid.IsPointWalkable(goal) ? goal : grid.CellCentre(_goalX, _goalY);
            int startCell = grid.Index(x, y);
            if (startCell == _goalCell)
            {
                _waypoints.Add(grid.CanTraverseSegment(start, goal) ? goal : grid.CellCentre(x, y));
                _status = RouteStatus.Found;
                return;
            }

            _startCell = startCell;
            _startPriority = OctileDistance(x, y, _goalX, _goalY);
        }

        public RouteJob(
            RobotFloorGrid grid,
            RobotRouteSearchBuffer buffer,
            RobotDirtIndex.Snapshot dirt,
            in DirtSearchRequest request,
            Func<int, int, bool>? isStandDeferred = null,
            int onlyBlock = -1
        )
            : this(grid, buffer, request.StartPlan)
        {
            if (
                !grid.TryFindReachableWalkable(
                    _start,
                    request.StartSnapRadius,
                    out int x,
                    out int y
                )
                || (onlyBlock < 0 && dirt.MaxMean < request.MinBlockDirt)
                || dirt.BlockCount == 0
                || onlyBlock >= dirt.BlockCount
            )
            {
                _status = RouteStatus.NoRoute;
                return;
            }

            _dirt = new DirtGoals(
                grid,
                dirt,
                request.MinBlockDirt,
                request.BrushRadius,
                request.IsBlockSkipped,
                isStandDeferred,
                onlyBlock
            );
            _startCell = grid.Index(x, y);
            _startPriority = 0f;
        }

        private RouteJob(RobotFloorGrid grid, RobotRouteSearchBuffer buffer, Vector2 start)
        {
            _grid = grid;
            _revision = grid.Revision;
            _epoch = grid.TransientEpoch;
            _buffer = buffer;
            _start = start;
        }

        public IReadOnlyList<Vector2> Waypoints =>
            _status == RouteStatus.Found ? _waypoints : Array.Empty<Vector2>();

        public DirtTargetResult Target { get; private set; }

        public bool Matches(RobotFloorGrid grid, Vector2 start) =>
            ReferenceEquals(grid, _grid)
            && _revision == grid.Revision
            && _epoch == grid.TransientEpoch
            && _start == start;

        public bool TryUpdateDirt(RobotDirtIndex.Snapshot dirt) =>
            _dirt is not null && _dirt.TryUpdate(dirt);

        public RouteStatus Step(int operations)
        {
            if (!Matches(_grid, _start))
            {
                _status = RouteStatus.NoRoute;
            }

            while (_status == RouteStatus.Pending && operations-- > 0)
            {
                if (!_searchStarted)
                {
                    StartSearch();
                }

                if (_smoother is not null)
                {
                    if (_smoother.Step())
                    {
                        _status = _waypoints.Count > 0 ? RouteStatus.Found : RouteStatus.NoRoute;
                    }
                }
                else
                {
                    SearchStep();
                }
            }

            return _status;
        }

        private void StartSearch()
        {
            _searchStarted = true;
            _buffer.BeginSearch(_grid.CellCount);
            _buffer.SetState(_startCell, 0f, -1);
            _buffer.HeapPush(_startCell, _startPriority);
            if (_dirt is not null)
            {
                _buffer.BeginGoals(_grid.CellCount);
            }
        }

        private void SearchStep()
        {
            if (_dirt is { NeedsCandidate: true })
            {
                if (_dirt.CheckCandidate() == RouteStatus.NoRoute)
                {
                    _status = RouteStatus.NoRoute;
                }

                return;
            }

            if (_dirt is { CurrentCell: >= 0 })
            {
                ScoreDirtAtCurrentCell(_dirt);
                return;
            }

            if (!_buffer.HeapHasItems)
            {
                CompleteSearch();
                return;
            }

            _buffer.HeapPop(out int cell, out float priority);
            int cx = cell % _grid.Width;
            int cy = cell / _grid.Width;
            float distance = _buffer.GetDist(cell);
            if (_dirt is null)
            {
                if (priority > distance + OctileDistance(cx, cy, _goalX, _goalY) + 1e-4f)
                {
                    return;
                }

                if (cell == _goalCell)
                {
                    _smoother = new RouteSmoother(
                        _grid,
                        _buffer,
                        _start,
                        _goalPoint,
                        cell,
                        _waypoints
                    );
                    return;
                }

                ExpandNeighbors(_grid, _buffer, cell, cx, cy, distance, _goalX, _goalY);
            }
            else if (priority <= distance + 1e-5f)
            {
                if (_bestCell >= 0 && priority > _bestDistance + TieEpsilonCells)
                {
                    CompleteSearch();
                    return;
                }

                _dirt.BeginCell(cell, cx, cy, priority);
            }
        }

        private void ScoreDirtAtCurrentCell(DirtGoals goals)
        {
            int current = goals.CurrentCell;
            if (!goals.ScoreNext(_buffer))
            {
                return;
            }

            float distance = goals.CurrentDistance;
            if (_buffer.HasGoal(current))
            {
                float dirt = _buffer.GoalDirt(current);
                int block = _buffer.GoalBlockId(current);
                if (
                    IsBetterGoal(
                        distance,
                        dirt,
                        block,
                        _bestCell,
                        _bestDistance,
                        _bestCoverage,
                        _bestBlock
                    )
                )
                {
                    _bestCell = current;
                    _bestDistance = distance;
                    _bestCoverage = dirt;
                    _bestBlock = block;
                }
            }

            ExpandNeighbors(
                _grid,
                _buffer,
                current,
                current % _grid.Width,
                current / _grid.Width,
                distance,
                goalCx: -1,
                goalCy: -1
            );
        }

        private void CompleteSearch()
        {
            if (_bestCell < 0)
            {
                _status = RouteStatus.NoRoute;
                return;
            }

            Vector2 stand = _grid.CellCentre(_bestCell % _grid.Width, _bestCell / _grid.Width);
            Target = new DirtTargetResult(
                true,
                _bestBlock,
                _bestCell,
                stand,
                _bestDistance * _grid.CellSize,
                _bestCoverage
            );
            _smoother = new RouteSmoother(_grid, _buffer, _start, stand, _bestCell, _waypoints);
        }
    }

    private sealed class DirtGoals
    {
        private readonly RobotFloorGrid _grid;
        private readonly float _threshold;
        private readonly int _pad;
        private readonly float _radiusSq;
        private readonly Func<int, bool>? _skip;
        private readonly Func<int, int, bool>? _defer;
        private readonly int _onlyBlock;
        private RobotDirtIndex.Snapshot _snapshot;
        private readonly HashSet<int> _examined = new();
        private int _candidateId;
        private int _cx;
        private int _cy;
        private int _minBx;
        private int _maxBx;
        private int _maxBy;
        private int _bx;
        private int _by;

        internal DirtGoals(
            RobotFloorGrid grid,
            RobotDirtIndex.Snapshot dirt,
            float threshold,
            float radius,
            Func<int, bool>? skip,
            Func<int, int, bool>? defer,
            int onlyBlock
        )
        {
            _grid = grid;
            _snapshot = dirt;
            _threshold = threshold;
            _pad = (int)MathF.Ceiling(radius / grid.CellSize);
            _radiusSq = radius * radius;
            _skip = skip;
            _defer = defer;
            _onlyBlock = onlyBlock;
            _candidateId = onlyBlock >= 0 ? onlyBlock : 0;
            NeedsCandidate = onlyBlock >= 0 || skip is not null;
        }

        internal bool NeedsCandidate { get; private set; }

        internal RouteStatus CheckCandidate()
        {
            int end = _onlyBlock >= 0 ? _onlyBlock + 1 : _snapshot.BlockCount;
            if (_candidateId >= end)
            {
                return RouteStatus.NoRoute;
            }

            int id = _candidateId++;
            _examined.Add(id);
            RobotDirtIndex.Block block = _snapshot.GetBlock(id);
            if ((_onlyBlock >= 0 || !(block.Mean < _threshold)) && _skip?.Invoke(id) != true)
            {
                foreach (float cell in block.Values)
                {
                    if (cell > MinDirtyCellValue)
                    {
                        _examined.Clear();
                        NeedsCandidate = false;
                        return RouteStatus.Found;
                    }
                }
            }

            return RouteStatus.Pending;
        }

        internal int CurrentCell { get; private set; } = -1;

        internal float CurrentDistance { get; private set; }

        internal void BeginCell(int current, int cx, int cy, float distance)
        {
            CurrentCell = current;
            CurrentDistance = distance;
            _cx = cx;
            _cy = cy;
            _minBx = Math.Max(0, cx - _pad) / DirtBlockSize;
            _maxBx = Math.Min(_snapshot.BlocksW - 1, (cx + _pad) / DirtBlockSize);
            _maxBy = Math.Min(_snapshot.BlocksH - 1, (cy + _pad) / DirtBlockSize);
            _bx = _minBx;
            _by = Math.Max(0, cy - _pad) / DirtBlockSize;
        }

        internal bool ScoreNext(RobotRouteSearchBuffer buffer)
        {
            if (_by > _maxBy || _bx > _maxBx)
            {
                CurrentCell = -1;
                return true;
            }

            int blockId = _by * _snapshot.BlocksW + _bx;
            if (_onlyBlock < 0 || blockId == _onlyBlock)
            {
                _examined.Add(blockId);
                RobotDirtIndex.Block block = _snapshot.GetBlock(blockId);
                if (
                    (_onlyBlock >= 0 || !(block.Mean < _threshold))
                    && _skip?.Invoke(blockId) != true
                    && _defer?.Invoke(blockId, CurrentCell) != true
                )
                {
                    float coverage = Score(block, _bx * DirtBlockSize, _by * DirtBlockSize);
                    if (coverage > MinDirtyCellValue)
                    {
                        buffer.RecordGoal(CurrentCell, blockId, coverage);
                    }
                }
            }

            if (++_bx > _maxBx)
            {
                _by++;
                _bx = _minBx;
            }

            return false;
        }

        internal bool TryUpdate(RobotDirtIndex.Snapshot dirt)
        {
            if (ReferenceEquals(_snapshot, dirt))
            {
                return true;
            }

            if (dirt.BlocksW != _snapshot.BlocksW || dirt.BlocksH != _snapshot.BlocksH)
            {
                return false;
            }

            foreach (int block in _examined)
            {
                RobotDirtIndex.Block old = _snapshot.GetBlock(block);
                RobotDirtIndex.Block current = dirt.GetBlock(block);
                if (
                    !ReferenceEquals(old, current)
                    && (_onlyBlock >= 0 || old.Mean >= _threshold || current.Mean >= _threshold)
                    && _skip?.Invoke(block) != true
                )
                {
                    return false;
                }
            }

            _snapshot = dirt;
            return true;
        }

        private float Score(RobotDirtIndex.Block block, int x0, int y0)
        {
            float wx = _grid.CentreX(_cx);
            float wy = _grid.CentreY(_cy);
            float coverage = 0f;
            for (int y = y0; y < Math.Min(_grid.Height, y0 + DirtBlockSize); y++)
            {
                float dy = _grid.CentreY(y) - wy;
                float dySq = dy * dy;
                if (dySq > _radiusSq)
                {
                    continue;
                }

                for (int x = x0; x < Math.Min(_grid.Width, x0 + DirtBlockSize); x++)
                {
                    float dirt = block.Values[(y - y0) * DirtBlockSize + x - x0];
                    float dx = _grid.CentreX(x) - wx;
                    if (
                        !(dirt <= MinDirtyCellValue)
                        && dx * dx + dySq <= _radiusSq
                        && _grid.HasCachedBrushLine(_cx, _cy, x, y)
                    )
                    {
                        coverage += dirt;
                    }
                }
            }

            return coverage;
        }
    }
}
