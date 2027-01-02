using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

/// <summary>
/// Lifecycle and interaction event kind emitted by <see cref="IWorldEncounters.Events"/> (C06).
/// </summary>
public enum EncounterEventKind
{
    /// <summary>Encounter group spawned and registered its actors and props.</summary>
    Spawned = 0,

    /// <summary>An actor entered the encounter's trigger volume.</summary>
    TriggerEntered = 1,

    /// <summary>A routed encounter actor arrived at its destination.</summary>
    Arrived = 2,

    /// <summary>The player interacted with an encounter actor or prop.</summary>
    Interacted = 3,

    /// <summary>Encounter group despawned and released all owned handles.</summary>
    Despawned = 4,
}

/// <summary>
/// Registered specification for an owned world encounter group of actors, props, triggers, and stock (C06).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EncounterSpec(
    NamespacedId Anchor,
    NamespacedId Look,
    int Seed,
    Area TriggerBounds,
    bool SolidFixture,
    IReadOnlyList<Item> Stock
)
{
    public NamespacedId Anchor { get; } = Anchor;
    public NamespacedId Look { get; } = Look;
    public int Seed { get; } = Seed;
    public Area TriggerBounds { get; } = TriggerBounds;
    public bool SolidFixture { get; } = SolidFixture;
    public IReadOnlyList<Item> Stock { get; } = SnapshotList.Copy(Stock);
}

/// <summary>
/// Command payload spawning a registered world encounter at a pose and optional navigation target (C06).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SpawnEncounter(
    NamespacedId Encounter,
    Pose Pose,
    Vector3 Destination,
    int Day
)
{
    public NamespacedId Encounter { get; } = Encounter;
    public Pose Pose { get; } = Pose;
    public Vector3 Destination { get; } = Destination;
    public int Day { get; } = Day;
}

/// <summary>
/// Immutable lifecycle event emitted for an owned world encounter (C06).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EncounterEvent(
    Handle Encounter,
    NamespacedId SpecId,
    EncounterEventKind Kind,
    Handle Actor
)
{
    public Handle Encounter { get; } = Encounter;
    public NamespacedId SpecId { get; } = SpecId;
    public EncounterEventKind Kind { get; } = Kind;
    public Handle Actor { get; } = Actor;
}

/// <summary>
/// Registers, spawns, routes, and despawns owned world encounters combining NPCs, props, triggers, and speech (C06).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>CustomerFactory.Plan</c>/<c>Build</c> calls,
/// custom NavMesh agents, manually placed trigger colliders, props (dealer crates/boards), and
/// speech bubbles assembled as one world event.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.EncounterAdapter</c>. Binds anchors, movement
/// destinations, actor look recipes, deterministic seeds, trigger volumes, and encounter stock;
/// builds actors through <c>CustomerFactory</c> and typed prefab recipes; routes agents via NavMesh;
/// registers interaction (<see cref="IInteraction"/>) and speech (<see cref="Presentation.ISpeech"/>)
/// handles automatically; publishes <see cref="INavigation.Topology"/> deltas only when
/// <see cref="EncounterSpec.SolidFixture"/> is true; and releases the entire encounter group
/// atomically on <see cref="Despawn"/> or world detach.</para>
/// </remarks>
public interface IWorldEncounters
{
    /// <summary>Registry of reusable world encounter specifications (C06).</summary>
    IContentRegistry<EncounterSpec> Encounters { get; }

    /// <summary>Spawns an owned world encounter group (C06).</summary>
    ICommand<SpawnEncounter> Spawn { get; }

    /// <summary>Emitted when an encounter spawns, triggers, arrives, interacts, or despawns (C06).</summary>
    IEventSource<EncounterEvent> Events { get; }

    /// <summary>Despawns an active encounter group by handle and releases its owned resources (C06).</summary>
    ICommand<Handle> Despawn { get; }
}
