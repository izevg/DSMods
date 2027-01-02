using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SaveView(NamespacedId Slot, long Generation, int Schema)
{
    public NamespacedId Slot { get; } = Slot;
    public long Generation { get; } = Generation;
    public int Schema { get; } = Schema;
}

/// <summary>
/// Fine-grained save, layout, and slot lifecycle phase reported by <see cref="ISaveLifecycle.Transition"/> (B06).
/// </summary>
public enum SaveStage
{
    /// <summary>Emitted immediately before native save data capture starts.</summary>
    BeforeCapture = 0,

    /// <summary>Emitted after native save data capture completes.</summary>
    AfterCapture = 1,

    /// <summary>Emitted before saved shop layout and fixtures apply during load.</summary>
    BeforeLayout = 2,

    /// <summary>Emitted immediately after saved shop layout application finishes.</summary>
    LayoutApplied = 3,

    /// <summary>Emitted once world restoration steps finish and actors/items are live.</summary>
    WorldReady = 4,

    /// <summary>Emitted after atomic disk commit of the save slot completes.</summary>
    Committed = 5,

    /// <summary>Emitted when a save or load transaction fails and rolls back.</summary>
    Failed = 6,

    /// <summary>Emitted only after confirmed deletion of a save slot on disk.</summary>
    SlotDeleted = 7,
}

/// <summary>
/// Immutable per-transaction save lifecycle notification emitted by <see cref="ISaveLifecycle.Transition"/> (B06).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SavePhase(
    NamespacedId Slot,
    long Generation,
    long Stamp,
    SaveStage Stage,
    bool Succeeded
)
{
    public NamespacedId Slot { get; } = Slot;
    public long Generation { get; } = Generation;
    public long Stamp { get; } = Stamp;
    public SaveStage Stage { get; } = Stage;
    public bool Succeeded { get; } = Succeeded;
}

/// <summary>
/// Queries the active save slot identity and emits ordered save, layout-apply, world-restore, and delete phases.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony hooks on <c>DepthSaves.ApplyLayout</c>,
/// <c>DepthSaves.Write</c>, <c>SaveSystem.Capture</c>, <c>SaveSystem.ApplyWorldSteps</c>, and
/// ad-hoc per-slot sidecar files lacking slot-deletion cleanup.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SaveAdapter</c>. Emits slot token, generation, save
/// stamp, <see cref="SaveStage"/>, and success across all eight phases; pairs generations atomically
/// with <see cref="IModSaveStore"/>; retains the last good state on failure; supports one-time legacy
/// sidecar import; and triggers deletion cleanup strictly after confirmed slot removal.</para>
/// </remarks>
public interface ISaveLifecycle
{
    /// <summary>Queries the active save slot identifier, generation, and schema version.</summary>
    IQuery<WorldKey, SaveView> Slot { get; }

    /// <summary>Emitted when a save capture begins.</summary>
    IEventSource<Change> Capturing { get; }

    /// <summary>Emitted when a save commit finishes.</summary>
    IEventSource<Change> Committed { get; }

    /// <summary>Emitted when a save slot finishes loading.</summary>
    IEventSource<Change> Loaded { get; }

    /// <summary>Emitted with fine-grained transaction phases spanning capture, layout, world restore, and slot deletion (B06).</summary>
    IEventSource<SavePhase> Transition { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct SaveBlockData(NamespacedId Key, int Schema, BinaryBlock Payload)
{
    public NamespacedId Key { get; } = Key;
    public int Schema { get; } = Schema;
    public BinaryBlock Payload { get; } = Payload;
}

/// <summary>
/// Reads, stages, serializes, and migrates owner-scoped binary save blocks paired to each save slot generation.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces raw <c>System.IO</c> sidecar files, unversioned
/// <c>SaveData</c> extension blobs, and manual backup schemes while honoring save-directory isolation.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ModSaveStoreAdapter</c>. Enforces owner namespace isolation,
/// writes atomically paired with <see cref="ISaveLifecycle"/> generations, preserves damaged payloads
/// when migration is blocked, and participates in smoke-test save isolation automatically.</para>
/// </remarks>
public interface IModSaveStore
{
    /// <summary>Reads an owner-scoped binary save block for the active slot.</summary>
    IQuery<NamespacedId, SaveBlockData> Read { get; }

    /// <summary>Stages an owner-scoped binary save block for the next atomic commit.</summary>
    ICommand<SaveBlockData> Stage { get; }

    /// <summary>Decorates payload serialization before staging.</summary>
    IDecorators<SaveBlockData, BinaryBlock> Serialize { get; }

    /// <summary>Decorates schema migration when loading older save blocks.</summary>
    IDecorators<SaveBlockData, SaveBlockData> Migrate { get; }
}

/// <summary>
/// Queries whether a playable shop world is currently attached and emits world attach/detach boundaries.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces hooks on <c>ShopGame.Initialising</c>/<c>Initialized</c>,
/// <c>ShopGame.InitSteps</c>, and <c>ShopGame.OnDestroy</c> for per-world setup and cleanup.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.WorldLifecycleAdapter</c>. Guarantees slot state
/// attachment completes before <see cref="Attached"/> fires and tears down all epoch-scoped handles
/// and leases before <see cref="Detached"/> completes.</para>
/// </remarks>
public interface IWorldLifecycle
{
    /// <summary>Queries whether the world for an epoch key is currently attached and active.</summary>
    IQuery<WorldKey, bool> Active { get; }

    /// <summary>Emitted once a playable shop world attaches.</summary>
    IEventSource<Change> Attached { get; }

    /// <summary>Emitted when a shop world detaches or unloads.</summary>
    IEventSource<Change> Detached { get; }
}
