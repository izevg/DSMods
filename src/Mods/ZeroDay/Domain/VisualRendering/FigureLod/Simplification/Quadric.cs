using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

[StructLayout(LayoutKind.Auto)]
internal struct Quadric
{
    private double _xx,
        _xy,
        _xz,
        _xw,
        _yy,
        _yz,
        _yw,
        _zz,
        _zw,
        _ww;

    internal void Add(Vector3 normal, Vector3 point, double weight = 1d)
    {
        double x = normal.X;
        double y = normal.Y;
        double z = normal.Z;
        double w = -(x * point.X + y * point.Y + z * point.Z);
        _xx += weight * x * x;
        _xy += weight * x * y;
        _xz += weight * x * z;
        _xw += weight * x * w;
        _yy += weight * y * y;
        _yz += weight * y * z;
        _yw += weight * y * w;
        _zz += weight * z * z;
        _zw += weight * z * w;
        _ww += weight * w * w;
    }

    internal void Merge(Quadric other)
    {
        _xx += other._xx;
        _xy += other._xy;
        _xz += other._xz;
        _xw += other._xw;
        _yy += other._yy;
        _yz += other._yz;
        _yw += other._yw;
        _zz += other._zz;
        _zw += other._zw;
        _ww += other._ww;
    }

    internal readonly double Evaluate(Vector3 position)
    {
        double x = position.X;
        double y = position.Y;
        double z = position.Z;
        return Math.Max(
            0d,
            _xx * x * x
                + _yy * y * y
                + _zz * z * z
                + _ww
                + 2d * (x * (_xy * y + _xz * z + _xw) + y * (_yz * z + _yw) + _zw * z)
        );
    }

    internal readonly (double Error, float T) Along(Vector3 start, Vector3 end)
    {
        double a = Evaluate(start);
        double b = Evaluate(end);
        double mid = Evaluate(Vector3.Lerp(start, end, 0.5f));
        double curvature = 2d * (a + b - 2d * mid);
        float t = a <= b ? 0f : 1f;
        if (curvature > 1e-20)
        {
            t = (float)Math.Clamp((a + curvature - b) / (2d * curvature), 0d, 1d);
        }
        else if (mid < Math.Min(a, b))
        {
            t = 0.5f;
        }

        return (Math.Max(0d, Evaluate(Vector3.Lerp(start, end, t))), t);
    }
}
