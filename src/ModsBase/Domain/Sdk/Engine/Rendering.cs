using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.Engine;

[StructLayout(LayoutKind.Auto)]
public readonly record struct QualityView(NamespacedId Preset, int ShadowResolution, float Distance)
{
    public NamespacedId Preset { get; } = Preset;
    public int ShadowResolution { get; } = ShadowResolution;
    public float Distance { get; } = Distance;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ShadowInput(Handle Camera, float Authored, float MaxDistance)
{
    public Handle Camera { get; } = Camera;
    public float Authored { get; } = Authored;
    public float MaxDistance { get; } = MaxDistance;
}

public interface IRenderBudgets
{
    IQuery<WorldKey, QualityView> Quality { get; }
    IDecorators<ShadowInput, float> Shadows { get; }
    ILeaseBroker<Handle, float> ShadowDistance { get; }
    ILeaseBroker<Handle, int> Atlas { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LightInput(
    Handle Light,
    float Distance,
    int CurrentTier,
    int FreeTiles
)
{
    public Handle Light { get; } = Light;
    public float Distance { get; } = Distance;
    public int CurrentTier { get; } = CurrentTier;
    public int FreeTiles { get; } = FreeTiles;
}

public interface ILighting
{
    IDecorators<LightInput, int> Tier { get; }
    IQuery<Handle, int> Cost { get; }
    ILeaseBroker<Handle, bool> Shadows { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PortalView(bool Street, bool Stairs, bool Boundary)
{
    public bool Street { get; } = Street;
    public bool Stairs { get; } = Stairs;
    public bool Boundary { get; } = Boundary;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct VisibilityInput(Handle Camera, Area Bounds, bool Conservative)
{
    public Handle Camera { get; } = Camera;
    public Area Bounds { get; } = Bounds;
    public bool Conservative { get; } = Conservative;
}

public interface IVisibility
{
    IQuery<Handle, PortalView> Portals { get; }
    IDecorators<VisibilityInput, bool> Visible { get; }
    ILeaseBroker<Handle, bool> VisibleState { get; }
}

public interface IMeshAssets
{
    IQuery<Handle, Area> Bounds { get; }
    ILeaseBroker<Handle, Asset> SharedMesh { get; }
    IEventSource<Change> Retiring { get; }
    ICommand<Revision> Invalidate { get; }
}
