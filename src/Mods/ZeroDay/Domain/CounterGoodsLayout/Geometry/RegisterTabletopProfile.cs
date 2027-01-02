using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Geometry.Slicing;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

/// <summary>
/// Authoritative geometric signature and 3-plane slice specification for widening
/// FX_RegisterCounter_Body's tabletop submesh (submesh 0) from 1.6400 m to 2.0008 m
/// while leaving cabinet, wooden slats, frames, and posters (submeshes 1..4) 1:1 original.
/// </summary>
public static class RegisterTabletopProfile
{
    public const int TabletopSubmeshIndex = 0;
    public const int ExpectedSubmeshCount = 5;

    public const float OriginalHalfWidthMeters = 0.8200f;
    public const float WidenedHalfWidthMeters = 1.0004f;
    public const float TotalWideningMeters = 0.3608f;

    // Peripheral shifts expressed in Register.Right (+right = toward printer/rack, -right = toward PC/POS).
    public const float RightGroupShiftMeters = 0.1600f;
    public const float LeftGroupShiftMeters = -0.1450f;
    public const float BagStandShiftMeters = 0.1450f;
    public const float EdgeMarginMinimumMeters = 0.0300f;

    private const float MinOriginalWidthMeters = 1.56f;
    private const float MaxOriginalWidthMeters = 1.72f;
    private const float MaxCenterAsymmetryMeters = 0.04f;
    private const float MaxGrommetComponentWidthMeters = 0.12f;
    private const float GrommetClearanceToleranceMeters = 0.001f;
    private const float WidenedBoundsToleranceMeters = 0.015f;

    // Canonical slice planes & band shifts in local coordinates where Register.Right == -localAxis
    // (shipping FX_RegisterCounter_Body: local X spans [-0.820, +0.820], right side is -X):
    //   [-0.820, -0.755] -> -0.1804 (right edge trim)
    //   [-0.755, -0.380] -> -0.1600 (printer & grommet -> -0.791)
    //   [-0.380, +0.790] -> +0.1450 (POS/card grommet -> +0.060, PC grommet -> +0.895)
    //   [+0.790, +0.820] -> +0.1804 (left edge trim)
    private static readonly float[] ShippingPlanes = [-0.7550f, -0.3800f, 0.7900f];
    private static readonly float[] ShippingShifts = [-0.1804f, -0.1600f, 0.1450f, 0.1804f];

    // Restrict each bridge's UV sampling strictly to the clean interior laminate band:
    //   Plane 0 (-0.755): sample inward (+X) only, avoiding the -0.820 outer dark trim and -0.631 printer grommet.
    //   Plane 1 (-0.380): wide clean laminate interior [-0.540, -0.220], clear of both printer and POS grommets.
    //   Plane 2 (+0.790): sample inward (-X) only (<= 6 mm), never crossing outward into the +0.7956..+0.820 dark wood trim.
    private static readonly MeshSliceUvRange[] ShippingPlaneUvRanges =
    [
        new(0.0f, 0.060f),
        new(-0.160f, 0.160f),
        new(-0.006f, 0.0f),
    ];

    // Mirrored slice planes & shifts when Register.Right == +localAxis:
    //   [-0.820, -0.790] -> -0.1804 (left edge trim)
    //   [-0.790, +0.380] -> -0.1450 (PC & POS/card grommets)
    //   [+0.380, +0.755] -> +0.1600 (printer & grommet)
    //   [+0.755, +0.820] -> +0.1804 (right edge trim)
    private static readonly float[] PositiveRightPlanes = [-0.7900f, 0.3800f, 0.7550f];
    private static readonly float[] PositiveRightShifts = [-0.1804f, -0.1450f, 0.1600f, 0.1804f];
    private static readonly MeshSliceUvRange[] PositiveRightPlaneUvRanges =
    [
        new(0.0f, 0.006f),
        new(-0.160f, 0.160f),
        new(-0.060f, 0.0f),
    ];

    [StructLayout(LayoutKind.Auto)]
    public readonly struct ValidationResult(bool isValid, string? reason)
        : IEquatable<ValidationResult>
    {
        public bool IsValid { get; } = isValid;
        public string? Reason { get; } = reason;

        public bool Equals(ValidationResult other) =>
            IsValid == other.IsValid
            && string.Equals(Reason, other.Reason, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ValidationResult other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(
                IsValid,
                Reason is null ? 0 : StringComparer.Ordinal.GetHashCode(Reason)
            );

        public static bool operator ==(ValidationResult left, ValidationResult right) =>
            left.Equals(right);

        public static bool operator !=(ValidationResult left, ValidationResult right) =>
            !left.Equals(right);
    }

    public static MeshSliceSpec CreateSliceSpec(int axisIndex, int rightAxisSign)
    {
        if (axisIndex is < 0 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(axisIndex));
        }

        if (rightAxisSign is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(rightAxisSign),
                rightAxisSign,
                "Right axis sign must be -1 or +1."
            );
        }

        return rightAxisSign < 0
            ? new MeshSliceSpec(
                TabletopSubmeshIndex,
                axisIndex,
                ShippingPlanes,
                ShippingShifts,
                planeUvRanges: ShippingPlaneUvRanges
            )
            : new MeshSliceSpec(
                TabletopSubmeshIndex,
                axisIndex,
                PositiveRightPlanes,
                PositiveRightShifts,
                planeUvRanges: PositiveRightPlaneUvRanges
            );
    }

    public static ValidationResult ValidateSourceMesh(
        MeshSliceData mesh,
        int axisIndex,
        int rightAxisSign
    )
    {
        if (mesh is null)
        {
            return new ValidationResult(false, "Mesh is null.");
        }

        if (ValidateSubmeshStructure(mesh) is { } structureError)
        {
            return new ValidationResult(false, structureError);
        }

        (float minAxis, float maxAxis) = ComputeSubmeshAxisSpan(
            mesh,
            TabletopSubmeshIndex,
            axisIndex
        );
        MeshSliceSpec spec = CreateSliceSpec(axisIndex, rightAxisSign);
        if (ValidateTabletopSpan(minAxis, maxAxis, spec.SlicePlanes) is { } spanError)
        {
            return new ValidationResult(false, spanError);
        }

        return AnySmallComponentCrossesPlanes(
            mesh,
            TabletopSubmeshIndex,
            axisIndex,
            spec.SlicePlanes
        )
            ? new ValidationResult(
                false,
                "A cable grommet or small tabletop component crosses a slice plane."
            )
            : new ValidationResult(true, null);
    }

    private static string? ValidateSubmeshStructure(MeshSliceData mesh)
    {
        if (mesh.SubmeshCount != ExpectedSubmeshCount)
        {
            return $"Expected {ExpectedSubmeshCount} submeshes, found {mesh.SubmeshCount}.";
        }

        for (int s = 0; s < ExpectedSubmeshCount; s++)
        {
            if (mesh.SubmeshTriangles(s).Length == 0)
            {
                return $"Submesh {s} has no triangles.";
            }
        }

        return null;
    }

    private static string? ValidateTabletopSpan(
        float minAxis,
        float maxAxis,
        ReadOnlySpan<float> planes
    )
    {
        float width = maxAxis - minAxis;
        if (width < MinOriginalWidthMeters || width > MaxOriginalWidthMeters)
        {
            return $"Tabletop width {width:F4} m outside expected [{MinOriginalWidthMeters:F2}, {MaxOriginalWidthMeters:F2}] m.";
        }

        float center = (minAxis + maxAxis) * 0.5f;
        if (MathF.Abs(center) > MaxCenterAsymmetryMeters)
        {
            return $"Tabletop center {center:F4} m exceeds asymmetry limit.";
        }

        return minAxis >= planes[0] || maxAxis <= planes[^1]
            ? "Tabletop bounds do not span all three slice planes."
            : null;
    }

    public static bool TryStretchTabletop(
        MeshSliceData source,
        int axisIndex,
        int rightAxisSign,
        out MeshSliceData? stretched,
        out string? failureReason
    )
    {
        ValidationResult check = ValidateSourceMesh(source, axisIndex, rightAxisSign);
        if (!check.IsValid)
        {
            stretched = null;
            failureReason = check.Reason;
            return false;
        }

        MeshSliceSpec spec = CreateSliceSpec(axisIndex, rightAxisSign);
        MeshSliceData candidate = MeshSliceStretcher.Stretch(source, spec);
        (float origMin, float origMax) = ComputeSubmeshAxisSpan(
            source,
            TabletopSubmeshIndex,
            axisIndex
        );
        (float newMin, float newMax) = ComputeSubmeshAxisSpan(
            candidate,
            TabletopSubmeshIndex,
            axisIndex
        );

        float expectedMin = origMin + spec.BandShifts[0];
        float expectedMax = origMax + spec.BandShifts[^1];
        if (
            candidate.SubmeshTriangles(TabletopSubmeshIndex).Length == 0
            || MathF.Abs(newMin - expectedMin) > WidenedBoundsToleranceMeters
            || MathF.Abs(newMax - expectedMax) > WidenedBoundsToleranceMeters
        )
        {
            stretched = null;
            failureReason = "Stretched tabletop bounds did not match expected widened dimensions.";
            return false;
        }

        stretched = candidate;
        failureReason = null;
        return true;
    }

    public static (float Min, float Max) ComputeSubmeshAxisSpan(
        MeshSliceData mesh,
        int submeshIndex,
        int axisIndex
    )
    {
        ReadOnlySpan<int> indices = mesh.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<Vector3> positions = mesh.Positions;
        float min = float.PositiveInfinity;
        float max = float.NegativeInfinity;
        for (int i = 0; i < indices.Length; i++)
        {
            float coord = MeshSliceStretcher.AxisCoord(positions[indices[i]], axisIndex);
            if (coord < min)
            {
                min = coord;
            }

            if (coord > max)
            {
                max = coord;
            }
        }

        return (min, max);
    }

    private static bool AnySmallComponentCrossesPlanes(
        MeshSliceData mesh,
        int submeshIndex,
        int axisIndex,
        ReadOnlySpan<float> planes
    )
    {
        ReadOnlySpan<int> indices = mesh.SubmeshTriangles(submeshIndex);
        ReadOnlySpan<Vector3> positions = mesh.Positions;
        var spatialIds = new Dictionary<(int X, int Y, int Z), int>();
        var parent = new List<int>();
        var coordById = new List<float>();

        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = GetSpatialId(positions[indices[i]], axisIndex, spatialIds, parent, coordById);
            int b = GetSpatialId(
                positions[indices[i + 1]],
                axisIndex,
                spatialIds,
                parent,
                coordById
            );
            int c = GetSpatialId(
                positions[indices[i + 2]],
                axisIndex,
                spatialIds,
                parent,
                coordById
            );
            Union(parent, a, b);
            Union(parent, a, c);
        }

        var bounds = new Dictionary<int, (float Min, float Max)>();
        for (int id = 0; id < parent.Count; id++)
        {
            int root = Find(parent, id);
            float coord = coordById[id];
            bounds[root] = bounds.TryGetValue(root, out (float Min, float Max) current)
                ? (MathF.Min(current.Min, coord), MathF.Max(current.Max, coord))
                : (coord, coord);
        }

        return AnySmallBoundsCrossPlanes(bounds, planes);
    }

    private static bool AnySmallBoundsCrossPlanes(
        Dictionary<int, (float Min, float Max)> bounds,
        ReadOnlySpan<float> planes
    )
    {
        foreach ((float min, float max) in bounds.Values)
        {
            if (max - min > MaxGrommetComponentWidthMeters)
            {
                continue;
            }

            for (int p = 0; p < planes.Length; p++)
            {
                if (
                    min < planes[p] + GrommetClearanceToleranceMeters
                    && max > planes[p] - GrommetClearanceToleranceMeters
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int GetSpatialId(
        Vector3 position,
        int axisIndex,
        Dictionary<(int X, int Y, int Z), int> spatialIds,
        List<int> parent,
        List<float> coordById
    )
    {
        const float quantize = 10000f;
        var key = (
            (int)MathF.Round(position.X * quantize),
            (int)MathF.Round(position.Y * quantize),
            (int)MathF.Round(position.Z * quantize)
        );
        if (!spatialIds.TryGetValue(key, out int id))
        {
            id = parent.Count;
            spatialIds.Add(key, id);
            parent.Add(id);
            coordById.Add(MeshSliceStretcher.AxisCoord(position, axisIndex));
        }

        return id;
    }

    private static int Find(List<int> parent, int x)
    {
        int p = parent[x];
        while (p != x)
        {
            int next = parent[p];
            parent[x] = next;
            x = p;
            p = next;
        }

        return x;
    }

    private static void Union(List<int> parent, int a, int b)
    {
        int ra = Find(parent, a);
        int rb = Find(parent, b);
        if (ra != rb)
        {
            parent[rb] = ra;
        }
    }
}
