using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;

internal sealed class CheckoutRollColumns
{
    private readonly Dictionary<int, float> _advance = [];

    internal float Offset(int column) => _advance.GetValueOrDefault(column);

    internal CheckoutRollAdvance Stage(int column, float native, bool staged)
    {
        CheckoutRollAdvance advance = CheckoutRollAdvance.Resolve(native, 0.08f, staged);
        if (staged)
        {
            _advance[column] = Offset(column) + advance.ExtraHeight;
        }

        return advance;
    }
}

[StructLayout(LayoutKind.Auto)]
internal readonly record struct CheckoutBagAdvance(float Prior, float Written)
{
    internal float? Rollback(float current, bool ownsCheckout, bool launched) =>
        ownsCheckout && !launched && current.Equals(Written) ? Prior : null;
}

[StructLayout(LayoutKind.Auto)]
internal readonly record struct CheckoutRollAdvance(float Thickness, float ExtraHeight)
{
    internal static CheckoutRollAdvance Resolve(float native, float max, bool staged)
    {
        if (!staged)
        {
            return new CheckoutRollAdvance(native, 0f);
        }

        const float diameter = RolledTapestrySpec.DiameterMeters;
        return new CheckoutRollAdvance(diameter, diameter - Math.Clamp(native, 0.004f, max));
    }
}

internal interface ITapestryRenderPort
{
    IDisposable Bind((int U0, int V0, int U1, int V1) frontUv);
}

internal sealed class TapestryLease : IDisposable
{
    private IDisposable? _binding;

    internal TapestryLease(ITapestryRenderPort render, (float U0, float V0, float U1, float V1) uv)
    {
        var rect = RolledTapestrySpec.QuantizeFrontUv(uv.U0, uv.V0, uv.U1, uv.V1);
        _binding = render.Bind(rect);
    }

    public void Dispose()
    {
        IDisposable? binding = _binding;
        _binding = null;
        binding?.Dispose();
    }
}
