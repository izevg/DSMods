using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

/// <summary>
/// Semantic scene entity role indexed by <see cref="IEntityIndex"/> (C01).
/// </summary>
public enum EntityRole
{
    /// <summary>Matches any indexed entity role.</summary>
    Any = 0,

    /// <summary>Noren curtain renderer (<c>NorenSway</c>).</summary>
    Noren = 1,

    /// <summary>Neon light fixture (<c>NeonFlicker</c>).</summary>
    Neon = 2,

    /// <summary>Ceiling fluorescent tube light (<c>HsTubeLights</c>).</summary>
    Tube = 3,

    /// <summary>Exterior or shopfront illuminated sign.</summary>
    Sign = 4,

    /// <summary>Street or storefront window renderer slot.</summary>
    Window = 5,

    /// <summary>In-world television or display screen surface.</summary>
    Screen = 6,

    /// <summary>Shelf rail or sign anchor geometry.</summary>
    ShelfAnchor = 7,

    /// <summary>Live customer actor (<c>CustomerAgent</c>).</summary>
    Customer = 8,

    /// <summary>Physical world product instance (<c>Product</c>).</summary>
    Product = 9,

    /// <summary>Placed shop furniture fixture.</summary>
    Fixture = 10,

    /// <summary>Physical storage or loose stock box.</summary>
    StorageBox = 11,
}

/// <summary>
/// Lifecycle transition kind emitted by <see cref="IEntityIndex.Changed"/> (C01).
/// </summary>
public enum EntityDeltaKind
{
    /// <summary>Entity was spawned or first indexed.</summary>
    Spawned = 0,

    /// <summary>Entity pose, state, or content binding updated.</summary>
    Updated = 1,

    /// <summary>Entity became inactive or returned to a pool.</summary>
    Disabled = 2,

    /// <summary>Entity was destroyed or detached with its world epoch.</summary>
    Retired = 3,

    /// <summary>Scene root or layout rebuilt and index revision advanced.</summary>
    Rebuilt = 4,
}

/// <summary>
/// Query filter selecting indexed entities by world epoch, semantic role, optional capability, and active state (C01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EntityFilter(
    WorldKey World,
    EntityRole Role,
    NamespacedId? Capability,
    bool IncludeInactive
)
{
    public WorldKey World { get; } = World;
    public EntityRole Role { get; } = Role;
    public NamespacedId? Capability { get; } = Capability;
    public bool IncludeInactive { get; } = IncludeInactive;
}

/// <summary>
/// Immutable snapshot record for one indexed world entity (C01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EntityEntry(
    Handle Entity,
    EntityRole Role,
    NamespacedId ContentId,
    Pose Pose,
    bool Active
)
{
    public Handle Entity { get; } = Entity;
    public EntityRole Role { get; } = Role;
    public NamespacedId ContentId { get; } = ContentId;
    public Pose Pose { get; } = Pose;
    public bool Active { get; } = Active;
}

/// <summary>
/// Revisioned immutable snapshot returned by <see cref="IEntityIndex.Find"/> (C01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EntitySnapshot(
    long Epoch,
    long Revision,
    IReadOnlyList<EntityEntry> Entries
)
{
    public long Epoch { get; } = Epoch;
    public long Revision { get; } = Revision;
    public IReadOnlyList<EntityEntry> Entries { get; } = SnapshotList.Copy(Entries);
}

/// <summary>
/// Incremental lifecycle change emitted by <see cref="IEntityIndex.Changed"/> (C01).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EntityDelta(
    Handle Entity,
    EntityRole Role,
    EntityDeltaKind Kind,
    long Revision
)
{
    public Handle Entity { get; } = Entity;
    public EntityRole Role { get; } = Role;
    public EntityDeltaKind Kind { get; } = Kind;
    public long Revision { get; } = Revision;
}

/// <summary>
/// Indexes world render roles, actors, fixtures, screens, and products by lifecycle without frame scene scans (C01).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces <c>FindObjectsByType&lt;Product&gt;</c>,
/// <c>FindObjectsByType&lt;CustomerAgent&gt;</c>, <c>FindObjectsByType&lt;NorenSway&gt;</c>,
/// <c>FindObjectsByType&lt;NeonFlicker&gt;</c>, <c>FindObjectsByType&lt;MeshRenderer&gt;</c>,
/// <c>FindObjectsByType&lt;MeshFilter&gt;</c>, and <c>GameObject.Find("world_street")</c>.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.EntityIndexAdapter</c>. Bootstraps scoped scene roots
/// once at attach, then tracks spawn, disable, pool reuse, attach, layout, unload, and model
/// revisions via lifecycle gateways. Keys every entity by epoch, generation, <see cref="EntityRole"/>,
/// and capability; captures immutable references to content IDs; includes inactive entities only
/// when <see cref="EntityFilter.IncludeInactive"/> is true; and performs zero frame-time scene scans
/// or reflection.</para>
/// </remarks>
public interface IEntityIndex
{
    /// <summary>Queries an immutable snapshot of indexed entities matching a filter (C01).</summary>
    IQuery<EntityFilter, EntitySnapshot> Find { get; }

    /// <summary>Emitted when indexed entities spawn, update, disable, retire, or rebuild (C01).</summary>
    IEventSource<EntityDelta> Changed { get; }
}
