using System;
using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public interface IDirtStandFilter
{
    bool IsBlockSkipped(int blockId);

    bool IsStandDeferred(int blockId, int standCellIndex);
}

public static partial class RobotRoutePlanner
{
    public const int LocalDirtRadiusCells = 10;

    public const int LocalDirtMaxPoppedCells = 96;

    private const int LocalMaxWindowSide = LocalDirtRadiusCells * 2 + 1;

    private const int LocalMaxWindowCells = LocalMaxWindowSide * LocalMaxWindowSide;

    private const int LocalMaxHeapEntries = LocalDirtMaxPoppedCells * 8 + 1;

    public static bool TryFindLocalDirt(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        RobotDirtIndex.Snapshot dirt,
        in DirtSearchRequest request,
        IList<Vector2> outputWaypoints,
        out DirtTargetResult result,
        Func<int, int, bool>? isStandDeferred = null,
        int radiusCells = LocalDirtRadiusCells,
        int maxPoppedCells = LocalDirtMaxPoppedCells
    )
    {
        var filter = new DelegateDirtStandFilter(request.IsBlockSkipped, isStandDeferred);
        return TryFindLocalDirt(
            grid,
            buffer,
            dirt,
            request.StartPlan,
            request.MinBlockDirt,
            request.StartSnapRadius,
            request.BrushRadius,
            ref filter,
            outputWaypoints,
            out result,
            radiusCells,
            maxPoppedCells
        );
    }

    public static bool TryFindLocalDirt<TFilter>(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        RobotDirtIndex.Snapshot dirt,
        Vector2 startPlan,
        float minBlockDirt,
        float startSnapRadius,
        float brushRadius,
        ref TFilter filter,
        IList<Vector2> outputWaypoints,
        out DirtTargetResult result,
        int radiusCells = LocalDirtRadiusCells,
        int maxPoppedCells = LocalDirtMaxPoppedCells
    )
        where TFilter : struct, IDirtStandFilter
    {
        outputWaypoints.Clear();
        result = default;
        if (
            !grid.TryFindReachableWalkable(startPlan, startSnapRadius, out int scx, out int scy)
            || dirt.MaxMean < minBlockDirt
            || dirt.BlockCount == 0
        )
        {
            return false;
        }

        int clampedRadius = Math.Clamp(radiusCells, 1, LocalDirtRadiusCells);
        int clampedMaxPopped = Math.Clamp(maxPoppedCells, 1, LocalDirtMaxPoppedCells);
        int minX = Math.Max(0, scx - clampedRadius);
        int maxX = Math.Min(grid.Width - 1, scx + clampedRadius);
        int minY = Math.Max(0, scy - clampedRadius);
        int maxY = Math.Min(grid.Height - 1, scy + clampedRadius);
        int windowW = maxX - minX + 1;
        int windowSize = windowW * (maxY - minY + 1);

        Span<float> dist = stackalloc float[LocalMaxWindowCells].Slice(0, windowSize);
        Span<short> parent = stackalloc short[LocalMaxWindowCells].Slice(0, windowSize);
        Span<short> heapCell = stackalloc short[LocalMaxHeapEntries];
        Span<float> heapKey = stackalloc float[LocalMaxHeapEntries];
        var search = new LocalDirtSearch(
            grid,
            dirt,
            minX,
            maxX,
            minY,
            maxY,
            windowW,
            minBlockDirt,
            brushRadius,
            dist,
            parent,
            heapCell,
            heapKey
        );
        if (!search.Run(scx, scy, clampedMaxPopped, ref filter))
        {
            return false;
        }

        return search.BuildResult(buffer, startPlan, outputWaypoints, out result);
    }

    private ref struct LocalDirtSearch
    {
        private readonly RobotFloorGrid _grid;
        private readonly RobotDirtIndex.Snapshot _dirt;
        private readonly int _minX;
        private readonly int _maxX;
        private readonly int _minY;
        private readonly int _maxY;
        private readonly int _windowW;
        private readonly float _minBlockDirt;
        private readonly int _brushPad;
        private readonly float _brushRadiusSq;
        private readonly Span<float> _dist;
        private readonly Span<short> _parent;
        private readonly Span<short> _heapCell;
        private readonly Span<float> _heapKey;
        private int _heapCount;
        private int _bestLocal;
        private float _bestDist;
        private float _bestDirt;
        private int _bestBlock;

        internal LocalDirtSearch(
            RobotFloorGrid grid,
            RobotDirtIndex.Snapshot dirt,
            int minX,
            int maxX,
            int minY,
            int maxY,
            int windowW,
            float minBlockDirt,
            float brushRadius,
            Span<float> dist,
            Span<short> parent,
            Span<short> heapCell,
            Span<float> heapKey
        )
        {
            _grid = grid;
            _dirt = dirt;
            _minX = minX;
            _maxX = maxX;
            _minY = minY;
            _maxY = maxY;
            _windowW = windowW;
            _minBlockDirt = minBlockDirt;
            _brushPad = (int)MathF.Ceiling(brushRadius / grid.CellSize);
            _brushRadiusSq = brushRadius * brushRadius;
            _dist = dist;
            _parent = parent;
            _heapCell = heapCell;
            _heapKey = heapKey;
            _dist.Fill(float.PositiveInfinity);
            _parent.Fill(-1);
            _heapCount = 0;
            _bestLocal = -1;
            _bestDist = float.PositiveInfinity;
            _bestDirt = -1f;
            _bestBlock = int.MaxValue;
        }

        internal bool Run<TFilter>(int scx, int scy, int maxPopped, ref TFilter filter)
            where TFilter : struct, IDirtStandFilter
        {
            int startLocal = (scy - _minY) * _windowW + (scx - _minX);
            _dist[startLocal] = 0f;
            HeapPush((short)startLocal, 0f);

            int popped = 0;
            while (_heapCount > 0 && popped < maxPopped)
            {
                HeapPop(out int localCell, out float currentDist);
                if (currentDist > _dist[localCell] + 1e-5f)
                {
                    continue;
                }

                if (_bestLocal >= 0 && currentDist > _bestDist + TieEpsilonCells)
                {
                    break;
                }

                popped++;
                int cx = _minX + (localCell % _windowW);
                int cy = _minY + (localCell / _windowW);
                ScoreCell(cx, cy, localCell, currentDist, ref filter);
                ExpandNeighbors(localCell, cx, cy, currentDist);
            }

            return _bestLocal >= 0;
        }

        internal readonly bool BuildResult(
            RobotRouteSearchBuffer buffer,
            Vector2 startPlan,
            IList<Vector2> outputWaypoints,
            out DirtTargetResult result
        )
        {
            int bestCx = _minX + (_bestLocal % _windowW);
            int bestCy = _minY + (_bestLocal / _windowW);
            Vector2 standPoint = _grid.CellCentre(bestCx, bestCy);
            List<Vector2> raw = buffer.RawPath;
            raw.Clear();

            int cursor = _bestLocal;
            while (cursor >= 0)
            {
                int cx = _minX + (cursor % _windowW);
                int cy = _minY + (cursor / _windowW);
                raw.Add(_grid.CellCentre(cx, cy));
                cursor = _parent[cursor];
            }

            raw.Reverse();
            SmoothRawPath(_grid, startPlan, standPoint, raw, outputWaypoints);
            result = new DirtTargetResult(
                found: true,
                blockId: _bestBlock,
                standCellIndex: _grid.Index(bestCx, bestCy),
                standPoint: standPoint,
                routeDistance: _bestDist * _grid.CellSize,
                cleanableDirt: _bestDirt
            );
            return outputWaypoints.Count > 0;
        }

        private void ScoreCell<TFilter>(
            int cx,
            int cy,
            int localCell,
            float currentDist,
            ref TFilter filter
        )
            where TFilter : struct, IDirtStandFilter
        {
            int globalCell = _grid.Index(cx, cy);
            int minBx = Math.Max(0, cx - _brushPad) / DirtBlockSize;
            int maxBx = Math.Min(_dirt.BlocksW - 1, (cx + _brushPad) / DirtBlockSize);
            int minBy = Math.Max(0, cy - _brushPad) / DirtBlockSize;
            int maxBy = Math.Min(_dirt.BlocksH - 1, (cy + _brushPad) / DirtBlockSize);

            for (int by = minBy; by <= maxBy; by++)
            {
                for (int bx = minBx; bx <= maxBx; bx++)
                {
                    int blockId = by * _dirt.BlocksW + bx;
                    RobotDirtIndex.Block block = _dirt.GetBlock(blockId);
                    if (
                        block.Mean < _minBlockDirt
                        || filter.IsBlockSkipped(blockId)
                        || filter.IsStandDeferred(blockId, globalCell)
                    )
                    {
                        continue;
                    }

                    float coverage = ScoreBlock(
                        block,
                        cx,
                        cy,
                        bx * DirtBlockSize,
                        by * DirtBlockSize
                    );
                    if (
                        coverage > MinDirtyCellValue
                        && IsBetterGoal(
                            currentDist,
                            coverage,
                            blockId,
                            _bestLocal,
                            _bestDist,
                            _bestDirt,
                            _bestBlock
                        )
                    )
                    {
                        _bestLocal = localCell;
                        _bestDist = currentDist;
                        _bestDirt = coverage;
                        _bestBlock = blockId;
                    }
                }
            }
        }

        private readonly float ScoreBlock(
            RobotDirtIndex.Block block,
            int cx,
            int cy,
            int x0,
            int y0
        )
        {
            float wx = _grid.CentreX(cx);
            float wy = _grid.CentreY(cy);
            float coverage = 0f;
            int y1 = Math.Min(_grid.Height, y0 + DirtBlockSize);
            int x1 = Math.Min(_grid.Width, x0 + DirtBlockSize);
            for (int y = y0; y < y1; y++)
            {
                float dy = _grid.CentreY(y) - wy;
                float dySq = dy * dy;
                if (dySq > _brushRadiusSq)
                {
                    continue;
                }

                for (int x = x0; x < x1; x++)
                {
                    float cellDirt = block.Values[(y - y0) * DirtBlockSize + x - x0];
                    float dx = _grid.CentreX(x) - wx;
                    if (
                        cellDirt > MinDirtyCellValue
                        && dx * dx + dySq <= _brushRadiusSq
                        && _grid.HasUnobstructedBrushLine(cx, cy, x, y)
                    )
                    {
                        coverage += cellDirt;
                    }
                }
            }

            return coverage;
        }

        private void ExpandNeighbors(int localCell, int cx, int cy, float currentDist)
        {
            float maxDist = _bestLocal >= 0 ? _bestDist + TieEpsilonCells : float.PositiveInfinity;
            for (int i = 0; i < 8; i++)
            {
                int dx = NeighborDx[i];
                int dy = NeighborDy[i];
                int nx = cx + dx;
                int ny = cy + dy;
                if (nx < _minX || nx > _maxX || ny < _minY || ny > _maxY)
                {
                    continue;
                }

                bool allowed =
                    i < 4 ? _grid.IsWalkable(nx, ny) : _grid.CanStepDiagonal(cx, cy, dx, dy);
                if (!allowed)
                {
                    continue;
                }

                float nextDist = currentDist + NeighborCost[i];
                if (nextDist > maxDist)
                {
                    continue;
                }

                int nLocal = (ny - _minY) * _windowW + (nx - _minX);
                if (nextDist + 1e-5f < _dist[nLocal])
                {
                    _dist[nLocal] = nextDist;
                    _parent[nLocal] = (short)localCell;
                    HeapPush((short)nLocal, nextDist);
                }
            }
        }

        private void HeapPush(short cell, float key)
        {
            int i = _heapCount++;
            while (i > 0)
            {
                int parentIdx = (i - 1) >> 1;
                if (_heapKey[parentIdx] <= key)
                {
                    break;
                }

                _heapCell[i] = _heapCell[parentIdx];
                _heapKey[i] = _heapKey[parentIdx];
                i = parentIdx;
            }

            _heapCell[i] = cell;
            _heapKey[i] = key;
        }

        private void HeapPop(out int cell, out float key)
        {
            cell = _heapCell[0];
            key = _heapKey[0];
            int last = --_heapCount;
            if (last <= 0)
            {
                return;
            }

            short moveCell = _heapCell[last];
            float moveKey = _heapKey[last];
            int i = 0;
            while (true)
            {
                int left = (i << 1) + 1;
                if (left >= last)
                {
                    break;
                }

                int right = left + 1;
                int smallest = right < last && _heapKey[right] < _heapKey[left] ? right : left;
                if (moveKey <= _heapKey[smallest])
                {
                    break;
                }

                _heapCell[i] = _heapCell[smallest];
                _heapKey[i] = _heapKey[smallest];
                i = smallest;
            }

            _heapCell[i] = moveCell;
            _heapKey[i] = moveKey;
        }
    }

    private readonly struct DelegateDirtStandFilter(
        Func<int, bool>? isBlockSkipped,
        Func<int, int, bool>? isStandDeferred
    ) : IDirtStandFilter
    {
        public bool IsBlockSkipped(int blockId) => isBlockSkipped?.Invoke(blockId) == true;

        public bool IsStandDeferred(int blockId, int standCellIndex) =>
            isStandDeferred?.Invoke(blockId, standCellIndex) == true;
    }
}
