using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal sealed class RobotBrushApproach
{
    private const float CooldownSeconds = 0.25f;
    private readonly Dictionary<Stand, Cooldown> _cooldowns = new();
    private RobotFloorGrid? _grid;
    private int _revision;
    private int _epoch;
    private Stand _target = new(-1, -1);
    private float _previousDirt = float.NaN;
    private int _blockedSteps;

    internal bool Refining { get; set; }

    internal bool HasTarget => _target.Cell >= 0;

    internal bool HasCooldown => _cooldowns.Count > 0;

    internal float NextAttempt { get; private set; }

    internal void Sync(RobotFloorGrid grid)
    {
        if (!Matches(grid))
        {
            Clear();
            _grid = grid;
            _revision = grid.Revision;
            _epoch = grid.TransientEpoch;
        }
    }

    internal bool Matches(RobotFloorGrid grid) =>
        ReferenceEquals(_grid, grid) && _revision == grid.Revision && _epoch == grid.TransientEpoch;

    internal bool Select(DirtTargetResult target)
    {
        var next = new Stand(target.BlockId, target.StandCellIndex);
        if (next == _target)
        {
            return false;
        }

        _target = next;
        Refining = false;
        _previousDirt = float.NaN;
        _blockedSteps = 0;
        return true;
    }

    internal void ObserveWipe(float remaining)
    {
        if (remaining < _previousDirt - 1e-5f)
        {
            _blockedSteps = 0;
        }

        _previousDirt = remaining;
    }

    internal bool RecordStep(bool blocked, float seconds)
    {
        _blockedSteps = blocked ? _blockedSteps + 1 : 0;
        if (_blockedSteps < 2)
        {
            return false;
        }

        _cooldowns[_target] = new Cooldown(seconds + CooldownSeconds, _previousDirt);
        NextAttempt = seconds + CooldownSeconds;
        Refining = false;
        return true;
    }

    internal bool IsDeferred(int block, int cell, float now, float dirt)
    {
        var key = new Stand(block, cell);
        if (!_cooldowns.TryGetValue(key, out Cooldown delay))
        {
            return false;
        }

        if (now < delay.Expires && !(dirt > delay.Dirt + 1e-5f))
        {
            NextAttempt = MathF.Min(NextAttempt, delay.Expires);
            return true;
        }

        _cooldowns.Remove(key);
        return false;
    }

    internal void Clear()
    {
        _grid = null;
        _target = new Stand(-1, -1);
        _previousDirt = float.NaN;
        _blockedSteps = 0;
        Refining = false;
        _cooldowns.Clear();
        NextAttempt = 0f;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Stand(int Block, int Cell);

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Cooldown(float Expires, float Dirt);
}
