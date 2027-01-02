using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal sealed class RobotDirtSource(DirtGrid grid)
{
    private static ConditionalWeakTable<DirtGrid, RobotDirtSource> s_sources = new();

    private readonly RobotDirtIndex _index = new(grid.w, grid.h, grid.BlocksW, grid.BlocksH);
    private RobotDirtIndex.Snapshot? _verified;
    private int _frame = -1;
    private int _version;
    private bool _compareAll;
    private int _minX = int.MaxValue;
    private int _minY = int.MaxValue;
    private int _maxX = -1;
    private int _maxY = -1;

    internal static RobotDirtSource For(DirtGrid grid) =>
        s_sources.GetValue(grid, static source => new RobotDirtSource(source));

    internal static bool TryReadCached(
        DirtGrid grid,
        int frame,
        out RobotDirtIndex.Snapshot? snapshot
    )
    {
        if (
            s_sources.TryGetValue(grid, out RobotDirtSource? source)
            && !source._compareAll
            && source._verified != null
            && source._frame == frame
            && source._version == grid.version
            && !source._index.HasFloorChanged(grid.floor)
        )
        {
            snapshot = source._verified;
            return true;
        }

        snapshot = null;
        return false;
    }

    internal static void Reset() =>
        s_sources = new ConditionalWeakTable<DirtGrid, RobotDirtSource>();

    internal static void PreserveDirtyRect(DirtGrid grid)
    {
        if (s_sources.TryGetValue(grid, out RobotDirtSource? source))
        {
            source.CaptureDirtyRect();
        }
    }

    internal static void Invalidate(DirtGrid grid)
    {
        if (s_sources.TryGetValue(grid, out RobotDirtSource? source))
        {
            source._compareAll = true;
        }
    }

    internal RobotDirtIndex.Snapshot Read(int frame)
    {
        bool floorChanged = _index.HasFloorChanged(grid.floor);
        if (
            !_compareAll
            && !floorChanged
            && _verified != null
            && _frame == frame
            && _version == grid.version
        )
        {
            return _verified;
        }

        CaptureDirtyRect();
        bool full =
            _compareAll
            || floorChanged
            || _verified is null
            || _maxX < _minX
            || _version == grid.version;
        var snapshot = new DirtGridSnapshot(grid.dirt, grid.floor, grid.BlocksW, grid.BlocksH);
        _verified = full
            ? _index.Update(snapshot, 0, 0, grid.w - 1, grid.h - 1, floorChanged)
            : _index.Update(snapshot, _minX, _minY, _maxX, _maxY, floorChanged);
        _compareAll = false;
        _frame = frame;
        _version = grid.version;
        _minX = _minY = int.MaxValue;
        _maxX = _maxY = -1;
        return _verified;
    }

    private void CaptureDirtyRect()
    {
        if (grid.version == _version || grid.dx1 < grid.dx0)
        {
            return;
        }

        // Set records the same rectangle for standalone writes and writes nested inside
        // Add, CleanBox and CleanSweep. Preserve it when the game's consumer clears it.
        _minX = Math.Min(_minX, grid.dx0);
        _minY = Math.Min(_minY, grid.dy0);
        _maxX = Math.Max(_maxX, grid.dx1);
        _maxY = Math.Max(_maxY, grid.dy1);
    }
}
