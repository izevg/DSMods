using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

internal sealed class RouteSmoother(
    RobotFloorGrid grid,
    RobotRouteSearchBuffer buffer,
    Vector2 start,
    Vector2 goal,
    int goalCell,
    List<Vector2> waypoints
)
{
    private readonly List<Vector2> _reverse = new(64);
    private int _parent = goalCell;
    private int _anchor = -1;
    private int _candidate;
    private bool _tracing;
    private bool _aborted;
    private RobotFloorGrid.SegmentTrace _trace;

    internal bool Step()
    {
        if (_aborted)
        {
            return true;
        }

        if (_parent >= 0)
        {
            _reverse.Add(grid.CellCentre(_parent % grid.Width, _parent / grid.Width));
            _parent = buffer.GetParent(_parent);
            return false;
        }

        if (_anchor < 0)
        {
            Initialize();
            return false;
        }

        if (_anchor == 0)
        {
            if (waypoints.Count == 0)
            {
                waypoints.Add(goal);
            }

            return true;
        }

        SmoothStep();
        return false;
    }

    private void Initialize()
    {
        _anchor = _reverse.Count - 1;
        if (grid.CanTraverseSegment(start, _reverse[_anchor]))
        {
            _reverse[_anchor] = start;
        }
        else if (!grid.HasUnobstructedSupportSegment(start, _reverse[_anchor]))
        {
            waypoints.Clear();
            _aborted = true;
            return;
        }
        else if (Vector2.DistanceSquared(start, _reverse[_anchor]) > 0.0004f)
        {
            waypoints.Add(_reverse[_anchor]);
        }

        if (grid.CanTraverseSegment(_reverse[0], goal))
        {
            _reverse[0] = goal;
        }
    }

    private void SmoothStep()
    {
        if (_candidate == _anchor - 1)
        {
            AddCandidate();
            return;
        }

        if (!_tracing)
        {
            _trace = grid.BeginSegment(_reverse[_anchor], _reverse[_candidate]);
            _tracing = true;
        }

        RouteStatus status = _trace.Step(16);
        if (status == RouteStatus.Pending)
        {
            return;
        }

        _tracing = false;
        if (status == RouteStatus.Found)
        {
            AddCandidate();
        }
        else
        {
            _candidate++;
        }
    }

    private void AddCandidate()
    {
        waypoints.Add(_reverse[_candidate]);
        _anchor = _candidate;
        _candidate = 0;
    }
}
