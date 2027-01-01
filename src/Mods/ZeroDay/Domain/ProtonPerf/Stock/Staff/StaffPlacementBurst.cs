using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

[StructLayout(LayoutKind.Auto)]
public record struct StaffPlacementBurst
{
    public const double MaxBurstDelaySeconds = 4.8;
    public const double PlacementTimeoutSeconds = 1.5;

    private double _first;
    private double _last;

    public bool HasPlacement { get; private set; }

    public void RecordPlacement(double now)
    {
        if (!HasPlacement)
        {
            _first = now;
            HasPlacement = true;
        }

        _last = now;
    }

    public readonly bool ShouldWait(double now, double quietSeconds, bool placingSameSlot) =>
        HasPlacement
        && quietSeconds > 0
        && placingSameSlot
        && now < _last + PlacementTimeoutSeconds
        && now < _first + MaxBurstDelaySeconds;
}
