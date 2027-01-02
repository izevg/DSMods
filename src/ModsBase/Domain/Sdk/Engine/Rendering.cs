using System.Collections.Generic;
using System.Numerics;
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

/// <summary>
/// Exposes rendering quality presets and arbitrates shadow distance and atlas budget overrides.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>HsQuality.Apply</c> and
/// <c>HsRenderBudget.LateUpdate</c> for camera shadow distance and atlas tuning.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.RenderBudgetsAdapter</c>. Binds quality presets and
/// render-budget gateways once at startup, enforces lease ownership on <see cref="ShadowDistance"/>
/// and <see cref="Atlas"/>, and restores baselines atomically on teardown.</para>
/// </remarks>
public interface IRenderBudgets
{
    /// <summary>Queries active rendering quality settings.</summary>
    IQuery<WorldKey, QualityView> Quality { get; }

    /// <summary>Decorates effective shadow distance for a camera.</summary>
    IDecorators<ShadowInput, float> Shadows { get; }

    /// <summary>Leases a reversible shadow distance override.</summary>
    ILeaseBroker<Handle, float> ShadowDistance { get; }

    /// <summary>Leases a reversible shadow atlas resolution override.</summary>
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

/// <summary>
/// Snapshot of an indexed shop lighting zone and its baseline photometric settings (B18).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LightZoneView(
    Handle Zone,
    NamespacedId Name,
    float Intensity,
    float Kelvin,
    Vector3 Tint
)
{
    public Handle Zone { get; } = Zone;
    public NamespacedId Name { get; } = Name;
    public float Intensity { get; } = Intensity;
    public float Kelvin { get; } = Kelvin;
    public Vector3 Tint { get; } = Tint;
}

/// <summary>
/// Revisioned collection of indexed lighting zones in the shop (B18).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LightZones(long Revision, IReadOnlyList<LightZoneView> Zones)
{
    public long Revision { get; } = Revision;
    public IReadOnlyList<LightZoneView> Zones { get; } = SnapshotList.Copy(Zones);
}

/// <summary>
/// Lease payload adjusting zone photometry, neon emission, sign glow, and baked lightmap grading (B18).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ZoneGrade(
    float Intensity,
    float Kelvin,
    Vector3 Tint,
    float EmissionScale,
    float SignGlow,
    bool CloneLightmaps
)
{
    public float Intensity { get; } = Intensity;
    public float Kelvin { get; } = Kelvin;
    public Vector3 Tint { get; } = Tint;
    public float EmissionScale { get; } = EmissionScale;
    public float SignGlow { get; } = SignGlow;
    public bool CloneLightmaps { get; } = CloneLightmaps;
}

/// <summary>
/// Controls light shadow tiers, indexed lighting zones, photometric presets, neon/sign glow, and color grading.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces scene scans for <c>HsTubeLights</c>, <c>NeonFlicker</c>,
/// <c>HsTimeOfDay.signLights</c>, and lightmap arrays for multi-zone mood lighting and shopfront presets.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.LightingAdapter</c>. Indexes tube, sign, and neon handles
/// via <see cref="World.IEntityIndex"/>; captures Kelvin, strength, tint, <c>baseEmission</c>/<c>baseLight</c>,
/// and sign entries through startup-bound typed refs; routes emission writes through
/// <see cref="ISurfaceStyles"/>; invalidates <c>lastMinute</c> once per commit; owns a scoped
/// post-processing volume and optional cloned lightmaps without altering shadow tiers; and restores
/// only values matching its last write on lease release.</para>
/// </remarks>
public interface ILighting
{
    /// <summary>Decorates dynamic shadow tier selection for a light handle.</summary>
    IDecorators<LightInput, int> Tier { get; }

    /// <summary>Queries tile cost of a light handle.</summary>
    IQuery<Handle, int> Cost { get; }

    /// <summary>Leases a reversible shadow-casting toggle on a light handle.</summary>
    ILeaseBroker<Handle, bool> Shadows { get; }

    /// <summary>Queries indexed shop lighting zones and their baseline photometry (B18).</summary>
    IQuery<WorldKey, LightZones> Zones { get; }

    /// <summary>Leases photometric, emission, sign-glow, and grading overrides for a lighting zone (B18).</summary>
    ILeaseBroker<Handle, ZoneGrade> Grade { get; }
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

/// <summary>
/// Queries visibility portals, decorates culling predicates, and leases reversible visibility states.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Coordinates custom visibility rules across street, stairs, and
/// floor boundaries without direct culling hooks.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.VisibilityAdapter</c>. Binds portal state per camera
/// generation, evaluates <see cref="Visible"/> without heap allocations, and restores leased
/// visibility states on scope teardown.</para>
/// </remarks>
public interface IVisibility
{
    /// <summary>Queries open portal visibility flags for a camera handle.</summary>
    IQuery<Handle, PortalView> Portals { get; }

    /// <summary>Decorates bounds visibility checks for a camera.</summary>
    IDecorators<VisibilityInput, bool> Visible { get; }

    /// <summary>Leases a reversible visibility override for an indexed target handle.</summary>
    ILeaseBroker<Handle, bool> VisibleState { get; }
}

/// <summary>
/// Queries mesh bounds, leases shared procedural mesh replacements, and coordinates mesh retirement.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Supports procedural LOD swaps and shared mesh replacements while
/// guaranteeing safe retirement without dangling Unity mesh references.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.MeshAssetsAdapter</c>. Stages replacement meshes prior
/// to swap, emits <see cref="Retiring"/> before disposing retired resources, and enforces
/// revision-checked invalidations.</para>
/// </remarks>
public interface IMeshAssets
{
    /// <summary>Queries local bounds of a mesh-bearing handle.</summary>
    IQuery<Handle, Area> Bounds { get; }

    /// <summary>Leases a reversible shared mesh asset binding on a handle.</summary>
    ILeaseBroker<Handle, Asset> SharedMesh { get; }

    /// <summary>Emitted before a shared mesh asset is retired.</summary>
    IEventSource<Change> Retiring { get; }

    /// <summary>Invalidates cached mesh bindings at a target revision.</summary>
    ICommand<Revision> Invalidate { get; }
}
