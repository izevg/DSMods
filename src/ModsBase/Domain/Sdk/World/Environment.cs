using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LightView(float Hour, float Exposure, Vector3 Direction)
{
    public float Hour { get; } = Hour;
    public float Exposure { get; } = Exposure;
    public Vector3 Direction { get; } = Direction;
}

/// <summary>
/// Queries time-of-day sunlight state, decorates exposure curves, and emits daylight phase transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony hooks on <c>HsTimeOfDay.Apply</c> for time-based
/// exposure curves and daylight phase listeners.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DaylightAdapter</c>. Composes exposure decorators once
/// per time-of-day revision without mutating private sky caches outside the single time gateway.</para>
/// </remarks>
public interface IDaylight
{
    /// <summary>Queries current hour, exposure, and sun direction.</summary>
    IQuery<WorldKey, LightView> Time { get; }

    /// <summary>Decorates effective daylight exposure for the current hour.</summary>
    IDecorators<LightView, float> Exposure { get; }

    /// <summary>Emitted when daylight phase transitions (morning, noon, dusk, night).</summary>
    IEventSource<Change> Phase { get; }
}

/// <summary>
/// Lease payload composing sky exposure, star dome, fog density/tint, and HDRI skybox overrides (B19).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SkyLayer(
    float Exposure,
    float StarIntensity,
    float FogDensity,
    Vector3 FogTint,
    Asset? Hdri
)
{
    public float Exposure { get; } = Exposure;
    public float StarIntensity { get; } = StarIntensity;
    public float FogDensity { get; } = FogDensity;
    public Vector3 FogTint { get; } = FogTint;
    public Asset? Hdri { get; } = Hdri;
}

/// <summary>
/// Registered exterior street scenery layer describing anchor, mesh, particles, and window recipe (B19).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StreetLayer(
    NamespacedId Anchor,
    Asset? Mesh,
    Asset? Particle,
    NamespacedId? WindowRecipe,
    bool VisibleByDefault
)
{
    public NamespacedId Anchor { get; } = Anchor;
    public Asset? Mesh { get; } = Mesh;
    public Asset? Particle { get; } = Particle;
    public NamespacedId? WindowRecipe { get; } = WindowRecipe;
    public bool VisibleByDefault { get; } = VisibleByDefault;
}

/// <summary>
/// Controls exterior reflections, leased sky/fog/star layers, and registered street scenery layers.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces <c>GameObject.Find("world_street")</c>, raw
/// <c>MeshRenderer</c> scans, custom AssetBundle window swaps, and unowned sky dome/particle roots.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ExteriorAdapter</c>. Samples the authored sky after time
/// application and composes exposure, HDRI, fog, and star grading once per time revision via
/// <see cref="Sky"/> leases; streams typed <see cref="Layers"/> mesh, window, and particle recipes
/// into an owned street root with explicit visibility membership using <see cref="IEntityIndex"/> and
/// <see cref="Engine.ISurfaceStyles"/>; and disposes cloned materials, particles, and domes atomically
/// on unload.</para>
/// </remarks>
public interface IExterior
{
    /// <summary>Queries whether exterior planar/probe reflections are active.</summary>
    IQuery<WorldKey, bool> Reflections { get; }

    /// <summary>Leases reflection probe update interval in frames.</summary>
    ILeaseBroker<Handle, int> ReflectionInterval { get; }

    /// <summary>Emitted when exterior environment state changes.</summary>
    IEventSource<Change> Changed { get; }

    /// <summary>Leases composed sky, fog, star dome, and HDRI overrides (B19).</summary>
    ILeaseBroker<Handle, SkyLayer> Sky { get; }

    /// <summary>Registry of exterior street scenery, particle, and replacement window layers (B19).</summary>
    IContentRegistry<StreetLayer> Layers { get; }
}
