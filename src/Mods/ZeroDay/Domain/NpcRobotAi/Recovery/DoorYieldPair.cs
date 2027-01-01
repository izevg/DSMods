using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

[StructLayout(LayoutKind.Auto)]
public readonly record struct DoorYieldPair
{
    private const float TimeoutSeconds = 8f;
    private readonly int _doorId;
    private readonly int _staffId;
    private readonly float _elapsed;

    private DoorYieldPair(int doorId, int staffId, float elapsed)
    {
        _doorId = doorId;
        _staffId = staffId;
        _elapsed = elapsed;
    }

    public bool TimedOut => _elapsed >= TimeoutSeconds;

    public bool Suppresses(int doorId, int staffId, bool inDoorZone) =>
        inDoorZone && TimedOut && Matches(doorId, staffId);

    public DoorYieldPair Advance(int doorId, int staffId, float dt) =>
        new(doorId, staffId, Matches(doorId, staffId) ? _elapsed + dt : dt);

    private bool Matches(int doorId, int staffId) => _doorId == doorId && _staffId == staffId;
}
