using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout.Slicing;

[StructLayout(LayoutKind.Auto)]
public readonly struct MeshSliceUvRange : IEquatable<MeshSliceUvRange>
{
    public MeshSliceUvRange(float minOffsetMeters, float maxOffsetMeters)
    {
        if (!float.IsFinite(minOffsetMeters) || minOffsetMeters > 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minOffsetMeters),
                minOffsetMeters,
                "Minimum UV offset must be finite and <= 0."
            );
        }

        if (!float.IsFinite(maxOffsetMeters) || maxOffsetMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxOffsetMeters),
                maxOffsetMeters,
                "Maximum UV offset must be finite and >= 0."
            );
        }

        MinOffsetMeters = minOffsetMeters;
        MaxOffsetMeters = maxOffsetMeters;
    }

    public static MeshSliceUvRange Unrestricted { get; } = new(-1e6f, 1e6f);

    public float MinOffsetMeters { get; }

    public float MaxOffsetMeters { get; }

    public bool Equals(MeshSliceUvRange other) =>
        MinOffsetMeters.Equals(other.MinOffsetMeters)
        && MaxOffsetMeters.Equals(other.MaxOffsetMeters);

    public override bool Equals(object? obj) => obj is MeshSliceUvRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(MinOffsetMeters, MaxOffsetMeters);

    public static bool operator ==(MeshSliceUvRange left, MeshSliceUvRange right) =>
        left.Equals(right);

    public static bool operator !=(MeshSliceUvRange left, MeshSliceUvRange right) =>
        !left.Equals(right);
}

public sealed class MeshSliceSpec
{
    private readonly float[] _slicePlanes;
    private readonly float[] _bandShifts;
    private readonly MeshSliceUvRange[]? _planeUvRanges;

    public MeshSliceSpec(
        int targetSubmesh,
        int axisIndex,
        ReadOnlySpan<float> slicePlanes,
        ReadOnlySpan<float> bandShifts,
        float uvStripInsetFraction = 0.05f,
        float minBridgeTileWidth = 0.04f,
        float maxBridgeTileWidth = 0.20f,
        int maxBridgeTilesPerPlane = 8,
        ReadOnlySpan<MeshSliceUvRange> planeUvRanges = default
    )
    {
        ValidateIndices(targetSubmesh, axisIndex);
        ValidatePlanesAndShifts(slicePlanes, bandShifts);
        ValidateBridgeParameters(
            uvStripInsetFraction,
            minBridgeTileWidth,
            maxBridgeTileWidth,
            maxBridgeTilesPerPlane
        );
        if (!planeUvRanges.IsEmpty && planeUvRanges.Length != slicePlanes.Length)
        {
            throw new ArgumentException(
                "Per-plane UV range count must match slice plane count when provided.",
                nameof(planeUvRanges)
            );
        }

        TargetSubmesh = targetSubmesh;
        AxisIndex = axisIndex;
        _slicePlanes = slicePlanes.ToArray();
        _bandShifts = bandShifts.ToArray();
        _planeUvRanges = planeUvRanges.IsEmpty ? null : planeUvRanges.ToArray();
        UvStripInsetFraction = uvStripInsetFraction;
        MinBridgeTileWidth = minBridgeTileWidth;
        MaxBridgeTileWidth = maxBridgeTileWidth;
        MaxBridgeTilesPerPlane = maxBridgeTilesPerPlane;
    }

    public int TargetSubmesh { get; }

    public int AxisIndex { get; }

    public ReadOnlySpan<float> SlicePlanes => _slicePlanes;

    public ReadOnlySpan<float> BandShifts => _bandShifts;

    public float UvStripInsetFraction { get; }

    public float MinBridgeTileWidth { get; }

    public float MaxBridgeTileWidth { get; }

    public int MaxBridgeTilesPerPlane { get; }

    public float TotalExpansion => _bandShifts[^1] - _bandShifts[0];

    public MeshSliceUvRange GetPlaneUvRange(int planeIndex) =>
        _planeUvRanges is not null ? _planeUvRanges[planeIndex] : MeshSliceUvRange.Unrestricted;

    private static void ValidateIndices(int targetSubmesh, int axisIndex)
    {
        if (targetSubmesh < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetSubmesh));
        }

        if (axisIndex is < 0 or > 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(axisIndex),
                axisIndex,
                "Axis index must be 0 (X), 1 (Y), or 2 (Z)."
            );
        }
    }

    private static void ValidatePlanesAndShifts(
        ReadOnlySpan<float> slicePlanes,
        ReadOnlySpan<float> bandShifts
    )
    {
        if (slicePlanes.Length == 0)
        {
            throw new ArgumentException(
                "At least one slice plane is required.",
                nameof(slicePlanes)
            );
        }

        if (bandShifts.Length != slicePlanes.Length + 1)
        {
            throw new ArgumentException(
                "Band shift count must equal slice plane count plus one.",
                nameof(bandShifts)
            );
        }

        for (int i = 0; i < slicePlanes.Length; i++)
        {
            if (!float.IsFinite(slicePlanes[i]) || (i > 0 && slicePlanes[i] <= slicePlanes[i - 1]))
            {
                throw new ArgumentException(
                    "Slice planes must be finite and strictly increasing.",
                    nameof(slicePlanes)
                );
            }
        }

        for (int i = 0; i < bandShifts.Length; i++)
        {
            if (!float.IsFinite(bandShifts[i]) || (i > 0 && bandShifts[i] < bandShifts[i - 1]))
            {
                throw new ArgumentException(
                    "Band shifts must be finite and non-decreasing.",
                    nameof(bandShifts)
                );
            }
        }
    }

    private static void ValidateBridgeParameters(
        float uvStripInsetFraction,
        float minBridgeTileWidth,
        float maxBridgeTileWidth,
        int maxBridgeTilesPerPlane
    )
    {
        if (!float.IsFinite(uvStripInsetFraction) || uvStripInsetFraction is < 0f or >= 0.45f)
        {
            throw new ArgumentOutOfRangeException(nameof(uvStripInsetFraction));
        }

        if (
            !float.IsFinite(minBridgeTileWidth)
            || !float.IsFinite(maxBridgeTileWidth)
            || minBridgeTileWidth <= 0f
            || maxBridgeTileWidth < minBridgeTileWidth
        )
        {
            throw new ArgumentOutOfRangeException(nameof(minBridgeTileWidth));
        }

        if (maxBridgeTilesPerPlane is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBridgeTilesPerPlane));
        }
    }
}
