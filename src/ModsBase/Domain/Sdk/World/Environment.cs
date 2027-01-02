using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LightView(float Hour, float Exposure, Vector3 Direction)
{
    public float Hour { get; } = Hour;
    public float Exposure { get; } = Exposure;
    public Vector3 Direction { get; } = Direction;
}

public interface IDaylight
{
    IQuery<WorldKey, LightView> Time { get; }
    IDecorators<LightView, float> Exposure { get; }
    IEventSource<Change> Phase { get; }
}

public interface IExterior
{
    IQuery<WorldKey, bool> Reflections { get; }
    ILeaseBroker<Handle, int> ReflectionInterval { get; }
    IEventSource<Change> Changed { get; }
}
