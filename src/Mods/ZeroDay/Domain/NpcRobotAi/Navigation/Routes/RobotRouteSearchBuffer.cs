using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

[StructLayout(LayoutKind.Auto)]
public readonly ref struct DirtGridSnapshot(
    ReadOnlySpan<float> dirt,
    ReadOnlySpan<bool> floor,
    int blocksW,
    int blocksH
)
{
    public ReadOnlySpan<float> Dirt { get; } = dirt;

    public ReadOnlySpan<bool> Floor { get; } = floor;

    public int BlocksW { get; } = blocksW;

    public int BlocksH { get; } = blocksH;
}

[StructLayout(LayoutKind.Auto)]
public readonly ref struct DirtSearchRequest(
    Vector2 startPlan,
    float minBlockDirt,
    Func<int, bool>? isBlockSkipped = null,
    float startSnapRadius = 0.25f,
    float brushRadius = 0.165f
)
{
    public Vector2 StartPlan { get; } = startPlan;

    public float MinBlockDirt { get; } = minBlockDirt;

    public Func<int, bool>? IsBlockSkipped { get; } = isBlockSkipped;

    public float StartSnapRadius { get; } = startSnapRadius;

    public float BrushRadius { get; } = brushRadius;
}

[StructLayout(LayoutKind.Auto)]
public readonly struct DirtTargetResult(
    bool found,
    int blockId,
    int standCellIndex,
    Vector2 standPoint,
    float routeDistance,
    float cleanableDirt
) : IEquatable<DirtTargetResult>
{
    public bool Found { get; } = found;

    public int BlockId { get; } = blockId;

    public int StandCellIndex { get; } = standCellIndex;

    public Vector2 StandPoint { get; } = standPoint;

    public float RouteDistance { get; } = routeDistance;

    public float CleanableDirt { get; } = cleanableDirt;

    public bool Equals(DirtTargetResult other) =>
        Found == other.Found
        && BlockId == other.BlockId
        && StandCellIndex == other.StandCellIndex
        && StandPoint == other.StandPoint
        && RouteDistance.Equals(other.RouteDistance)
        && CleanableDirt.Equals(other.CleanableDirt);

    public override bool Equals(object? obj) => obj is DirtTargetResult other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(Found, BlockId, StandCellIndex, StandPoint, RouteDistance, CleanableDirt);

    public static bool operator ==(DirtTargetResult left, DirtTargetResult right) =>
        left.Equals(right);

    public static bool operator !=(DirtTargetResult left, DirtTargetResult right) =>
        !left.Equals(right);
}

public sealed class RobotRouteSearchBuffer
{
    private float[] _dist = Array.Empty<float>();
    private int[] _parent = Array.Empty<int>();
    private int[] _stamp = Array.Empty<int>();
    private int[] _goalStamp = Array.Empty<int>();
    private int[] _goalBlockId = Array.Empty<int>();
    private float[] _goalDirt = Array.Empty<float>();
    private int[] _heapCell = Array.Empty<int>();
    private float[] _heapKey = Array.Empty<float>();
    private int _generation;
    private int _goalGeneration;
    private int _heapCount;

    internal List<Vector2> RawPath { get; } = new(256);

    public int Capacity => _dist.Length;

    internal void EnsureCapacity(int cellCount)
    {
        if (_dist.Length >= cellCount)
        {
            return;
        }

        _dist = new float[cellCount];
        _parent = new int[cellCount];
        _stamp = new int[cellCount];
        _goalStamp = new int[cellCount];
        _goalBlockId = new int[cellCount];
        _goalDirt = new float[cellCount];
        int heapCapacity = Math.Max(256, cellCount * 2);
        _heapCell = new int[heapCapacity];
        _heapKey = new float[heapCapacity];
        _generation = 0;
        _goalGeneration = 0;
    }

    internal void BeginSearch(int cellCount)
    {
        EnsureCapacity(cellCount);
        _heapCount = 0;
        _generation++;
        if (_generation == int.MaxValue)
        {
            Array.Clear(_stamp, 0, _stamp.Length);
            _generation = 1;
        }
    }

    internal void BeginGoals(int cellCount)
    {
        EnsureCapacity(cellCount);
        _goalGeneration++;
        if (_goalGeneration == int.MaxValue)
        {
            Array.Clear(_goalStamp, 0, _goalStamp.Length);
            _goalGeneration = 1;
        }
    }

    internal bool HasGoal(int cellIndex) => _goalStamp[cellIndex] == _goalGeneration;

    internal int GoalBlockId(int cellIndex) => _goalBlockId[cellIndex];

    internal float GoalDirt(int cellIndex) => _goalDirt[cellIndex];

    internal void RecordGoal(int cellIndex, int blockId, float cleanableDirt)
    {
        if (
            _goalStamp[cellIndex] != _goalGeneration
            || cleanableDirt > _goalDirt[cellIndex] + 1e-5f
            || (
                MathF.Abs(cleanableDirt - _goalDirt[cellIndex]) <= 1e-5f
                && blockId < _goalBlockId[cellIndex]
            )
        )
        {
            _goalStamp[cellIndex] = _goalGeneration;
            _goalBlockId[cellIndex] = blockId;
            _goalDirt[cellIndex] = cleanableDirt;
        }
    }

    internal float GetDist(int cellIndex) =>
        _stamp[cellIndex] == _generation ? _dist[cellIndex] : float.PositiveInfinity;

    internal int GetParent(int cellIndex) => _parent[cellIndex];

    internal void SetState(int cellIndex, float dist, int parent)
    {
        _stamp[cellIndex] = _generation;
        _dist[cellIndex] = dist;
        _parent[cellIndex] = parent;
    }

    internal bool HeapHasItems => _heapCount > 0;

    internal void HeapPush(int cellIndex, float key)
    {
        if (_heapCount >= _heapCell.Length)
        {
            int nextSize = _heapCell.Length * 2;
            Array.Resize(ref _heapCell, nextSize);
            Array.Resize(ref _heapKey, nextSize);
        }

        int i = _heapCount++;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (_heapKey[parent] <= key)
            {
                break;
            }

            _heapCell[i] = _heapCell[parent];
            _heapKey[i] = _heapKey[parent];
            i = parent;
        }

        _heapCell[i] = cellIndex;
        _heapKey[i] = key;
    }

    internal void HeapPop(out int cellIndex, out float key)
    {
        cellIndex = _heapCell[0];
        key = _heapKey[0];
        int last = --_heapCount;
        if (last <= 0)
        {
            return;
        }

        int moveCell = _heapCell[last];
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
