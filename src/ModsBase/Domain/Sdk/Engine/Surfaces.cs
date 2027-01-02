using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Engine;

/// <summary>
/// Alpha blending mode supported by <see cref="ISurfaceStyles"/> material recipes (C02).
/// </summary>
public enum SurfaceBlendMode
{
    /// <summary>Opaque lit surface.</summary>
    Opaque = 0,

    /// <summary>Alpha-tested cutout surface.</summary>
    Cutout = 1,

    /// <summary>Alpha-blended transparent surface.</summary>
    Transparent = 2,
}

/// <summary>
/// Lease key addressing one indexed entity's semantic renderer material slot (C02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SurfaceSlot(Handle Entity, int MaterialIndex, NamespacedId Role)
{
    public Handle Entity { get; } = Entity;
    public int MaterialIndex { get; } = MaterialIndex;
    public NamespacedId Role { get; } = Role;
}

/// <summary>
/// Registered shader profile and blend recipe used by <see cref="ISurfaceStyles"/> (C02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SurfaceRecipe(
    NamespacedId ShaderProfile,
    SurfaceBlendMode BlendMode,
    bool CloneMaterial,
    float Cutoff
)
{
    public NamespacedId ShaderProfile { get; } = ShaderProfile;
    public SurfaceBlendMode BlendMode { get; } = BlendMode;
    public bool CloneMaterial { get; } = CloneMaterial;
    public float Cutoff { get; } = Cutoff;
}

/// <summary>
/// Lease payload applying semantic texture, tint, emission, mask, and HDRI overrides to a <see cref="SurfaceSlot"/> (C02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SurfaceStyle(
    NamespacedId? Recipe,
    Vector4 BaseColor,
    Asset? Albedo,
    Asset? Emission,
    Asset? Normal,
    Asset? Back,
    float Smoothness,
    Asset? Hdri,
    Vector4 ForegroundTint,
    Vector4 BackgroundTint
)
{
    public NamespacedId? Recipe { get; } = Recipe;
    public Vector4 BaseColor { get; } = BaseColor;
    public Asset? Albedo { get; } = Albedo;
    public Asset? Emission { get; } = Emission;
    public Asset? Normal { get; } = Normal;
    public Asset? Back { get; } = Back;
    public float Smoothness { get; } = Smoothness;
    public Asset? Hdri { get; } = Hdri;
    public Vector4 ForegroundTint { get; } = ForegroundTint;
    public Vector4 BackgroundTint { get; } = BackgroundTint;
}

/// <summary>
/// Immutable inspection snapshot describing the active style applied to a <see cref="SurfaceSlot"/> (C02).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SurfaceView(
    SurfaceSlot Slot,
    NamespacedId ShaderProfile,
    SurfaceBlendMode BlendMode,
    Vector4 BaseColor,
    float Smoothness,
    bool Cloned
)
{
    public SurfaceSlot Slot { get; } = Slot;
    public NamespacedId ShaderProfile { get; } = ShaderProfile;
    public SurfaceBlendMode BlendMode { get; } = BlendMode;
    public Vector4 BaseColor { get; } = BaseColor;
    public float Smoothness { get; } = Smoothness;
    public bool Cloned { get; } = Cloned;
}

/// <summary>
/// Manages semantic material recipes, scoped property-block and shader overrides, and surface inspection (C02).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces raw <c>MaterialPropertyBlock</c> writes, hardcoded shader
/// strings (<c>_BaseMap</c>, <c>Hshop/Noren</c>, URP Lit), procedural curtain recoloring, TV screen
/// texture binding, card back materials, street window swaps, and neon emission overrides.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SurfaceAdapter</c>. Resolves semantic renderer roles via
/// <see cref="World.IEntityIndex"/> and validates material schemas once at attach. Maps semantic
/// channels (BaseColor, Albedo, Emission, Normal, Back, Smoothness, HDRI, curtain masks, and window
/// shader profiles) to cached shader property IDs, merges per-slot property blocks, allocates owned
/// material clones only when shader changes require them, bakes procedural output textures off the
/// hot path, preserves external writes, and restores baselines atomically on lease disposal.</para>
/// </remarks>
public interface ISurfaceStyles
{
    /// <summary>Registry of named shader and blend surface recipes (C02).</summary>
    IContentRegistry<SurfaceRecipe> Recipes { get; }

    /// <summary>Leases a reversible material/property-block style on a semantic surface slot (C02).</summary>
    ILeaseBroker<SurfaceSlot, SurfaceStyle> Apply { get; }

    /// <summary>Queries the resolved material profile and active properties of a surface slot (C02).</summary>
    IQuery<SurfaceSlot, SurfaceView> Inspect { get; }
}
