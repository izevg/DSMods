using System;
using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public sealed class RobotFloorGrid
{
    public const float DefaultCellSize = 0.0625f;
    public const float DefaultChassisRadius = 0.18f;

    private readonly bool[] _floorSupport;
    private readonly bool[] _staticSolid;
    private readonly bool[] _staticWalkable;
    private readonly bool[] _solid;
    private readonly bool[] _walkable;

    public RobotFloorGrid(
        float originX,
        float originY,
        int width,
        int height,
        float cellSize = DefaultCellSize,
        float chassisRadius = DefaultChassisRadius
    )
    {
        if (width <= 0 || height <= 0 || cellSize <= 0f || chassisRadius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        OriginX = originX;
        OriginY = originY;
        Width = width;
        Height = height;
        CellSize = cellSize;
        ChassisRadius = chassisRadius;
        int count = width * height;
        _floorSupport = new bool[count];
        _staticSolid = new bool[count];
        _staticWalkable = new bool[count];
        _solid = new bool[count];
        _walkable = new bool[count];
    }

    public float OriginX { get; }

    public float OriginY { get; }

    public int Width { get; }

    public int Height { get; }

    public float CellSize { get; }

    public float ChassisRadius { get; }

    public int CellCount => _walkable.Length;

    private readonly Dictionary<long, bool> _brushLines = new();
    private const int MaxCachedBrushLines = 8192;

    public int Revision { get; private set; }

    public int TransientEpoch { get; private set; }

    public float CentreX(int cx) => OriginX + (cx + 0.5f) * CellSize;

    public float CentreY(int cy) => OriginY + (cy + 0.5f) * CellSize;

    public Vector2 CellCentre(int cx, int cy) => new(CentreX(cx), CentreY(cy));

    public int Index(int cx, int cy) => cy * Width + cx;

    public bool InBounds(int cx, int cy) => (uint)cx < (uint)Width && (uint)cy < (uint)Height;

    public bool TryCellOf(float x, float y, out int cx, out int cy)
    {
        cx = (int)MathF.Floor((x - OriginX) / CellSize);
        cy = (int)MathF.Floor((y - OriginY) / CellSize);
        return InBounds(cx, cy);
    }

    public bool HasFloorSupport(int cx, int cy) => InBounds(cx, cy) && _floorSupport[Index(cx, cy)];

    public bool IsSolidObstacle(int cx, int cy) =>
        !InBounds(cx, cy) || !_floorSupport[Index(cx, cy)] || _solid[Index(cx, cy)];

    public bool IsWalkable(int cx, int cy) => InBounds(cx, cy) && _walkable[Index(cx, cy)];

    public bool IsPointWalkable(Vector2 planPoint) =>
        TryCellOf(planPoint.X, planPoint.Y, out int cx, out int cy) && _walkable[Index(cx, cy)];

    public bool CanStepDiagonal(int cx, int cy, int dx, int dy) =>
        IsWalkable(cx + dx, cy + dy) && IsWalkable(cx + dx, cy) && IsWalkable(cx, cy + dy);

    public void BeginStaticBuild()
    {
        _brushLines.Clear();
        Array.Clear(_floorSupport, 0, _floorSupport.Length);
        Array.Clear(_staticSolid, 0, _staticSolid.Length);
        Array.Clear(_staticWalkable, 0, _staticWalkable.Length);
    }

    public void SetFloorSupport(int cx, int cy, bool supported)
    {
        if (InBounds(cx, cy))
        {
            _floorSupport[Index(cx, cy)] = supported;
        }
    }

    public void SetStaticObstacle(int cx, int cy)
    {
        if (InBounds(cx, cy))
        {
            _staticSolid[Index(cx, cy)] = true;
        }
    }

    public void FinalizeStaticErosion()
    {
        ProcessStaticErosionRows(0, Height);
        CompleteStaticErosion();
    }

    public void ProcessStaticErosionRows(int startRow, int endRowExclusive)
    {
        int clampedStart = Math.Max(0, startRow);
        int clampedEnd = Math.Min(Height, endRowExclusive);
        if (clampedEnd <= clampedStart)
        {
            return;
        }

        _ = ProcessStaticErosionCells(clampedStart * Width, (clampedEnd - clampedStart) * Width);
    }

    public int ProcessStaticErosionCells(int startCellIndex, int maxCells)
    {
        int total = Width * Height;
        int start = Math.Max(0, startCellIndex);
        int end = Math.Min(total, start + Math.Max(0, maxCells));
        int radiusCells = (int)MathF.Ceiling(ChassisRadius / CellSize + 0.5f);
        float radiusSq = ChassisRadius * ChassisRadius;
        for (int idx = start; idx < end; idx++)
        {
            int cy = idx / Width;
            int cx = idx - cy * Width;
            _staticWalkable[idx] =
                _floorSupport[idx]
                && !_staticSolid[idx]
                && IsClearOfStaticBoundaries(cx, cy, radiusCells, radiusSq);
        }

        return end;
    }

    public void CompleteStaticErosion() => BeginDynamicOverlay();

    public void BeginDynamicOverlay()
    {
        _brushLines.Clear();
        Array.Copy(_staticSolid, _solid, _solid.Length);
        Array.Copy(_staticWalkable, _walkable, _walkable.Length);
        Revision++;
    }

    public void MarkObstacleRect(float x0, float y0, float x1, float y1) =>
        MarkObstacleRect(x0, y0, x1, y1, ChassisRadius);

    public void MarkObstacleRect(float x0, float y0, float x1, float y1, float erodeRadius)
    {
        if (_brushLines.Count > 0)
        {
            _brushLines.Clear();
        }

        float minX = MathF.Min(x0, x1);
        float maxX = MathF.Max(x0, x1);
        float minY = MathF.Min(y0, y1);
        float maxY = MathF.Max(y0, y1);
        float r = MathF.Max(0f, erodeRadius);
        float rSq = r * r;

        int cx0 = Math.Max(0, (int)MathF.Floor((minX - r - OriginX) / CellSize));
        int cx1 = Math.Min(Width - 1, (int)MathF.Floor((maxX + r - OriginX) / CellSize));
        int cy0 = Math.Max(0, (int)MathF.Floor((minY - r - OriginY) / CellSize));
        int cy1 = Math.Min(Height - 1, (int)MathF.Floor((maxY + r - OriginY) / CellSize));

        for (int cy = cy0; cy <= cy1; cy++)
        {
            float py = CentreY(cy);
            float dy = DistanceToInterval(py, minY, maxY);
            float dySq = dy * dy;
            if (dySq > rSq)
            {
                continue;
            }

            int row = cy * Width;
            for (int cx = cx0; cx <= cx1; cx++)
            {
                float px = CentreX(cx);
                float dx = DistanceToInterval(px, minX, maxX);
                if (dx == 0f && dy == 0f)
                {
                    _solid[row + cx] = true;
                    _walkable[row + cx] = false;
                }
                else if (dx * dx + dySq <= rSq)
                {
                    _walkable[row + cx] = false;
                }
            }
        }
    }

    public void MarkWalkableBlocked(int cx, int cy)
    {
        if (IsWalkable(cx, cy))
        {
            _walkable[Index(cx, cy)] = false;
            TransientEpoch++;
        }
    }

    internal enum TraceMode
    {
        Walkable,
        NonSolid,
        SupportedNonSolid,
    }

    public bool HasUnobstructedSupportSegment(Vector2 from, Vector2 to)
    {
        if (
            !TryCellOf(from.X, from.Y, out int x0, out int y0)
            || !TryCellOf(to.X, to.Y, out int x1, out int y1)
            || !CellPasses(x0, y0, TraceMode.SupportedNonSolid)
            || !CellPasses(x1, y1, TraceMode.SupportedNonSolid)
        )
        {
            return false;
        }

        if (x0 == x1 && y0 == y1)
        {
            return true;
        }

        return TraverseSupercover(from, to, x0, y0, x1, y1, TraceMode.SupportedNonSolid);
    }

    public bool CanStepMonotonicEscape(Vector2 from, Vector2 to, Vector2 safeTarget)
    {
        if (!IsPointWalkable(safeTarget) || !HasUnobstructedSupportSegment(from, to))
        {
            return false;
        }

        float fromDistSq = Vector2.DistanceSquared(from, safeTarget);
        float toDistSq = Vector2.DistanceSquared(to, safeTarget);
        if (toDistSq >= fromDistSq - 1e-7f)
        {
            return false;
        }

        Vector2 connector = safeTarget - from;
        Vector2 step = to - from;
        float connectorLen = connector.Length();
        float stepLen = step.Length();
        if (connectorLen <= 1e-5f || stepLen <= 1e-5f || stepLen > connectorLen + 0.01f)
        {
            return false;
        }

        return Vector2.Dot(step, connector) >= 0.85f * stepLen * connectorLen;
    }

    public bool CanTraverseSegment(Vector2 from, Vector2 to)
    {
        SegmentTrace trace = BeginSegment(from, to);
        return trace.Step(int.MaxValue) == RouteStatus.Found;
    }

    internal SegmentTrace BeginSegment(Vector2 from, Vector2 to)
    {
        if (
            !TryCellOf(from.X, from.Y, out int x0, out int y0)
            || !TryCellOf(to.X, to.Y, out int x1, out int y1)
            || !IsWalkable(x0, y0)
            || !IsWalkable(x1, y1)
        )
        {
            return default;
        }

        return new SegmentTrace(this, from, to, x0, y0, x1, y1, TraceMode.Walkable);
    }

    internal bool HasCachedBrushLine(int fromX, int fromY, int toX, int toY)
    {
        long key = ((long)Index(fromX, fromY) << 32) | (uint)Index(toX, toY);
        if (_brushLines.TryGetValue(key, out bool visible))
        {
            return visible;
        }

        visible = HasUnobstructedBrushLine(fromX, fromY, toX, toY);
        if (_brushLines.Count < MaxCachedBrushLines)
        {
            _brushLines.Add(key, visible);
        }

        return visible;
    }

    public bool HasUnobstructedBrushLine(int fromCx, int fromCy, int toCx, int toCy)
    {
        if (!HasFloorSupport(fromCx, fromCy) || IsSolidObstacle(toCx, toCy))
        {
            return false;
        }

        if (fromCx == toCx && fromCy == toCy)
        {
            return true;
        }

        return TraverseSupercover(
            CellCentre(fromCx, fromCy),
            CellCentre(toCx, toCy),
            fromCx,
            fromCy,
            toCx,
            toCy,
            TraceMode.NonSolid
        );
    }

    public bool TryFindNearestWalkable(
        Vector2 planPoint,
        float maxRadius,
        out int bestCx,
        out int bestCy
    ) =>
        TryFindWalkableCandidate(
            planPoint,
            maxRadius,
            requireConnector: false,
            out bestCx,
            out bestCy
        );

    public bool TryFindReachableWalkable(
        Vector2 planPoint,
        float maxRadius,
        out int bestCx,
        out int bestCy
    ) =>
        TryFindWalkableCandidate(
            planPoint,
            maxRadius,
            requireConnector: true,
            out bestCx,
            out bestCy
        );

    private bool TryFindWalkableCandidate(
        Vector2 planPoint,
        float maxRadius,
        bool requireConnector,
        out int bestCx,
        out int bestCy
    )
    {
        bestCx = -1;
        bestCy = -1;
        if (TryCellOf(planPoint.X, planPoint.Y, out int scx, out int scy) && IsWalkable(scx, scy))
        {
            bestCx = scx;
            bestCy = scy;
            return true;
        }

        float maxRadiusSq = maxRadius * maxRadius;
        int minCx = Math.Max(0, (int)MathF.Floor((planPoint.X - maxRadius - OriginX) / CellSize));
        int maxCx = Math.Min(
            Width - 1,
            (int)MathF.Floor((planPoint.X + maxRadius - OriginX) / CellSize)
        );
        int minCy = Math.Max(0, (int)MathF.Floor((planPoint.Y - maxRadius - OriginY) / CellSize));
        int maxCy = Math.Min(
            Height - 1,
            (int)MathF.Floor((planPoint.Y + maxRadius - OriginY) / CellSize)
        );

        float bestDistSq = maxRadiusSq + 0.0001f;
        for (int cy = minCy; cy <= maxCy; cy++)
        {
            float dy = CentreY(cy) - planPoint.Y;
            float dySq = dy * dy;
            if (dySq > bestDistSq)
            {
                continue;
            }

            int row = cy * Width;
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                if (!_walkable[row + cx])
                {
                    continue;
                }

                float dx = CentreX(cx) - planPoint.X;
                float distSq = dx * dx + dySq;
                if (
                    distSq < bestDistSq
                    && (
                        !requireConnector
                        || HasUnobstructedSupportSegment(planPoint, CellCentre(cx, cy))
                    )
                )
                {
                    bestDistSq = distSq;
                    bestCx = cx;
                    bestCy = cy;
                }
            }
        }

        return bestCx >= 0;
    }

    private bool IsClearOfStaticBoundaries(int cx, int cy, int radiusCells, float radiusSq)
    {
        for (int dy = -radiusCells; dy <= radiusCells; dy++)
        {
            float distY = dy == 0 ? 0f : (Math.Abs(dy) - 0.5f) * CellSize;
            float distYSq = distY * distY;
            if (distYSq > radiusSq)
            {
                continue;
            }

            int ny = cy + dy;
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                float distX = dx == 0 ? 0f : (Math.Abs(dx) - 0.5f) * CellSize;
                if (distX * distX + distYSq > radiusSq)
                {
                    continue;
                }

                int nx = cx + dx;
                if (!InBounds(nx, ny))
                {
                    return false;
                }

                int nIdx = Index(nx, ny);
                if (!_floorSupport[nIdx] || _staticSolid[nIdx])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool TraverseSupercover(
        Vector2 from,
        Vector2 to,
        int x,
        int y,
        int x1,
        int y1,
        TraceMode mode
    )
    {
        var trace = new SegmentTrace(this, from, to, x, y, x1, y1, mode);
        return trace.Step(int.MaxValue) == RouteStatus.Found;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    internal struct SegmentTrace
    {
        private readonly RobotFloorGrid? _grid;
        private readonly int _endX;
        private readonly int _endY;
        private readonly int _stepX;
        private readonly int _stepY;
        private readonly float _deltaX;
        private readonly float _deltaY;
        private readonly TraceMode _mode;
        private int _x;
        private int _y;
        private int _remaining;
        private float _maxX;
        private float _maxY;

        internal SegmentTrace(
            RobotFloorGrid grid,
            Vector2 from,
            Vector2 to,
            int x,
            int y,
            int endX,
            int endY,
            TraceMode mode
        )
        {
            _grid = grid;
            _x = x;
            _y = y;
            _endX = endX;
            _endY = endY;
            _mode = mode;
            _remaining = Math.Abs(endX - x) + Math.Abs(endY - y) + 2;
            float dx = to.X - from.X;
            float dy = to.Y - from.Y;
            _stepX = dx > 0f ? 1 : (dx < 0f ? -1 : 0);
            _stepY = dy > 0f ? 1 : (dy < 0f ? -1 : 0);
            _deltaX = _stepX != 0 ? grid.CellSize / MathF.Abs(dx) : float.PositiveInfinity;
            _deltaY = _stepY != 0 ? grid.CellSize / MathF.Abs(dy) : float.PositiveInfinity;
            float boundaryX = grid.OriginX + (_stepX > 0 ? x + 1 : x) * grid.CellSize;
            float boundaryY = grid.OriginY + (_stepY > 0 ? y + 1 : y) * grid.CellSize;
            _maxX = _stepX != 0 ? (boundaryX - from.X) / dx : float.PositiveInfinity;
            _maxY = _stepY != 0 ? (boundaryY - from.Y) / dy : float.PositiveInfinity;
        }

        internal RouteStatus Step(int count)
        {
            if (_grid is null)
            {
                return RouteStatus.NoRoute;
            }

            while (_remaining > 0 && count > 0 && (_x != _endX || _y != _endY))
            {
                _remaining--;
                count--;
                if (!MoveNext(_grid) || !_grid.CellPasses(_x, _y, _mode))
                {
                    return RouteStatus.NoRoute;
                }
            }

            if (_x == _endX && _y == _endY)
            {
                return RouteStatus.Found;
            }

            return _remaining > 0 ? RouteStatus.Pending : RouteStatus.NoRoute;
        }

        private bool MoveNext(RobotFloorGrid grid)
        {
            if (MathF.Abs(_maxX - _maxY) <= 1e-5f)
            {
                if (
                    !grid.CellPasses(_x + _stepX, _y, _mode)
                    || !grid.CellPasses(_x, _y + _stepY, _mode)
                )
                {
                    return false;
                }

                _x += _stepX;
                _y += _stepY;
                _maxX += _deltaX;
                _maxY += _deltaY;
            }
            else if (_maxX < _maxY)
            {
                _x += _stepX;
                _maxX += _deltaX;
            }
            else
            {
                _y += _stepY;
                _maxY += _deltaY;
            }

            return true;
        }
    }

    private bool CellPasses(int cx, int cy, TraceMode mode) =>
        mode switch
        {
            TraceMode.Walkable => IsWalkable(cx, cy),
            TraceMode.SupportedNonSolid => HasFloorSupport(cx, cy) && !IsSolidObstacle(cx, cy),
            _ => !IsSolidObstacle(cx, cy),
        };

    private static float DistanceToInterval(float value, float min, float max)
    {
        if (value < min)
        {
            return min - value;
        }

        return value > max ? value - max : 0f;
    }
}
