using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

/// <summary>
/// Physical item custody operation executed via <see cref="IItemCustody.Move"/> (C12).
/// </summary>
public enum CustodyAction
{
    /// <summary>Spawn a tracked physical item instance with stable custody identity.</summary>
    Spawn = 0,

    /// <summary>Exchange or replace a physical item atomically (e.g., trade or unbox).</summary>
    Exchange = 1,

    /// <summary>Mount a physical item into a fixture or media device while suspending world physics.</summary>
    Mount = 2,

    /// <summary>Eject a mounted physical item back to a holder or loose world pose.</summary>
    Eject = 3,

    /// <summary>Release custody of a physical item to a safe loose world position.</summary>
    Release = 4,
}

/// <summary>
/// Command payload requesting an atomic physical item custody transition (C12).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ItemTransfer(
    CustodyAction Action,
    Handle Item,
    Handle Destination,
    Item Spec,
    Pose FallbackPose
)
{
    public CustodyAction Action { get; } = Action;
    public Handle Item { get; } = Item;
    public Handle Destination { get; } = Destination;
    public Item Spec { get; } = Spec;
    public Pose FallbackPose { get; } = FallbackPose;
}

/// <summary>
/// Immutable transition event emitted when an item's physical custody changes (C12).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ItemTransition(
    CustodyAction Action,
    Handle Item,
    Handle PreviousHolder,
    Handle CurrentHolder,
    PortStatus Status
)
{
    public CustodyAction Action { get; } = Action;
    public Handle Item { get; } = Item;
    public Handle PreviousHolder { get; } = PreviousHolder;
    public Handle CurrentHolder { get; } = CurrentHolder;
    public PortStatus Status { get; } = Status;
}

/// <summary>
/// Immutable custody location snapshot returned by <see cref="IItemCustody.Locate"/> (C12).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CustodyView(
    Handle Item,
    Handle Holder,
    NamespacedId Product,
    Pose Pose,
    bool Mounted
)
{
    public Handle Item { get; } = Item;
    public Handle Holder { get; } = Holder;
    public NamespacedId Product { get; } = Product;
    public Pose Pose { get; } = Pose;
    public bool Mounted { get; } = Mounted;
}

/// <summary>
/// Manages atomic physical item spawning, exchange, device mounting, ejection, and save-restore custody (C12).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony hooks on <c>ShopWorld.SpawnProduct</c>,
/// <c>SaveSystem.Capture</c>, and <c>SaveSystem.ApplyWorldSteps</c> for mounted TV discs, loose
/// item save projection, and atomic item spawn/trade/unbox replacements without duplication.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.CustodyAdapter</c>. Validates held item and destination
/// handle generations before every transition; associates each mounted item with one native loose-save
/// record and an owner-scoped state block during <see cref="ISaveLifecycle"/> capture; reconciles
/// spawned instances before world restore completes; releases items to <see cref="ItemTransfer.FallbackPose"/>
/// if a saved mount target is absent; and guarantees single-instance conservation (never duplicating
/// a physical item).</para>
/// </remarks>
public interface IItemCustody
{
    /// <summary>Submits an atomic physical item spawn, exchange, mount, eject, or release command (C12).</summary>
    ICommand<ItemTransfer> Move { get; }

    /// <summary>Emitted when an item transitions between world, hand, fixture, or mounted custody (C12).</summary>
    IEventSource<ItemTransition> Changed { get; }

    /// <summary>Queries the current holder, product ID, pose, and mount status of an item handle (C12).</summary>
    IQuery<Handle, CustodyView> Locate { get; }
}
