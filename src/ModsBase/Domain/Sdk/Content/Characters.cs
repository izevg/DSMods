using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LookSpec(
    NamespacedId Archetype,
    Asset Body,
    NamespacedId Outfit,
    NamespacedId Motion
)
{
    public NamespacedId Archetype { get; } = Archetype;
    public Asset Body { get; } = Body;
    public NamespacedId Outfit { get; } = Outfit;
    public NamespacedId Motion { get; } = Motion;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LookInput(NamespacedId Role, IReadOnlyList<NamespacedId> Eligible)
{
    public NamespacedId Role { get; } = Role;
    public IReadOnlyList<NamespacedId> Eligible { get; } = SnapshotList.Copy(Eligible);
}

/// <summary>
/// Registers character appearance presets and decorates actor look selection.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces direct reflection into <c>CustomerFactory.Plan</c>/<c>Build</c>
/// and <c>CustomerVisual</c> when spawning custom NPCs or collector actors.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CharacterCatalogAdapter</c>. Compiles typed look recipes
/// against publicized <c>CustomerFactory</c> APIs at attach, caches actor handles by world epoch,
/// and validates generation before serving <see cref="Inspect"/> queries.</para>
/// </remarks>
public interface ICharacterCatalog
{
    /// <summary>Registry of character look specifications.</summary>
    IContentRegistry<LookSpec> Looks { get; }

    /// <summary>Decorates look selection for a spawned role.</summary>
    IDecorators<LookInput, NamespacedId> Choose { get; }

    /// <summary>Queries the active look ID of an actor handle.</summary>
    IQuery<Handle, NamespacedId> Inspect { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct OutfitSpec(
    Asset Garment,
    NamespacedId Fabric,
    IReadOnlyList<Asset> Accessories,
    Asset? Hair,
    Asset? Makeup
)
{
    public Asset Garment { get; } = Garment;
    public NamespacedId Fabric { get; } = Fabric;
    public IReadOnlyList<Asset> Accessories { get; } = SnapshotList.Copy(Accessories);
    public Asset? Hair { get; } = Hair;
    public Asset? Makeup { get; } = Makeup;
}

/// <summary>
/// Registers actor wardrobe outfits and queries the outfit worn by an indexed character.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Enables custom garments, hair, and accessories for NPCs without
/// direct renderer or <c>CustomerVisual</c> field reflection.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.WardrobeAdapter</c>. Binds frozen outfit specifications
/// once during actor construction and resolves worn IDs from the indexed actor table with zero
/// per-frame allocations.</para>
/// </remarks>
public interface IWardrobe
{
    /// <summary>Registry of outfit specifications.</summary>
    IContentRegistry<OutfitSpec> Outfits { get; }

    /// <summary>Queries the currently worn outfit ID for an actor handle.</summary>
    IQuery<Handle, NamespacedId> Worn { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MotionSpec(Asset Clips, NamespacedId Rig, float PlaybackRate)
{
    public Asset Clips { get; } = Clips;
    public NamespacedId Rig { get; } = Rig;
    public float PlaybackRate { get; } = PlaybackRate;
}

/// <summary>
/// Registers character motion sets, queries live poses, and leases reversible motion overrides.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces direct <c>HsCustomerMotion</c> mutations for idle and
/// encounter overrides.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CharacterMotionAdapter</c>. Binds motion controllers on
/// actor creation via publicized members, enforces single-owner lease arbitration on
/// <see cref="Override"/>, and restores previous state atomically on lease release or actor despawn.</para>
/// </remarks>
public interface ICharacterMotion
{
    /// <summary>Registry of motion clip specifications.</summary>
    IContentRegistry<MotionSpec> Motions { get; }

    /// <summary>Queries the current world pose of a character handle.</summary>
    IQuery<Handle, Pose> Pose { get; }

    /// <summary>Leases a reversible motion override for an actor handle.</summary>
    ILeaseBroker<Handle, NamespacedId> Override { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SpringView(int BoneCount, bool Held)
{
    public int BoneCount { get; } = BoneCount;
    public bool Held { get; } = Held;
}

/// <summary>
/// Exposes VRM spring-bone dynamics state and rebound lifecycle events for character actors.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Lets visual and physics mods observe spring-bone settlement
/// without probing VRM runtime internals.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.VrmDynamicsAdapter</c>. Subscribes to actor lifecycle
/// bindings via startup-verified delegates and emits immutable rebound notifications only when
/// spring state transitions.</para>
/// </remarks>
public interface IVrmDynamics
{
    /// <summary>Queries spring-bone count and hold state for an actor handle.</summary>
    IQuery<Handle, SpringView> State { get; }

    /// <summary>Emitted when an actor's spring dynamics rebound or reset.</summary>
    IEventSource<Change> Rebound { get; }
}
