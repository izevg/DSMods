using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

/// <summary>
/// Authoring lifecycle stage emitted by <see cref="IItemEditor.Stages"/> (C08).
/// </summary>
public enum EditStageKind
{
    /// <summary>Active draft fields or attachments changed.</summary>
    Changed = 0,

    /// <summary>Selected product format changed in the editor.</summary>
    FormatChanged = 1,

    /// <summary>Emitted immediately before an edited item commits to disk.</summary>
    BeforeSave = 2,

    /// <summary>Emitted after an edited item commits successfully.</summary>
    AfterSave = 3,

    /// <summary>Emitted when saving or staging an item edit failed.</summary>
    Failed = 4,

    /// <summary>Emitted when an authored item is recycled or deleted.</summary>
    Recycled = 5,
}

/// <summary>
/// Registered editor tab or attachment panel specification hosted inside <see cref="IItemEditor"/> (C08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EditorPanel(
    TextRef TabLabel,
    NamespacedId AttachmentSlot,
    IReadOnlyList<GoodsFormat> Formats,
    int Order
)
{
    public TextRef TabLabel { get; } = TabLabel;
    public NamespacedId AttachmentSlot { get; } = AttachmentSlot;
    public IReadOnlyList<GoodsFormat> Formats { get; } = SnapshotList.Copy(Formats);
    public int Order { get; } = Order;
}

/// <summary>
/// Immutable lifecycle event emitted during item editor authoring and save/recycle transactions (C08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct EditStage(
    NamespacedId ItemId,
    GoodsFormat Format,
    EditStageKind Kind,
    bool Succeeded
)
{
    public NamespacedId ItemId { get; } = ItemId;
    public GoodsFormat Format { get; } = Format;
    public EditStageKind Kind { get; } = Kind;
    public bool Succeeded { get; } = Succeeded;
}

/// <summary>
/// Command payload staging or removing an owner-scoped attachment (such as a video file) on an edited item (C08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct AttachmentEdit(
    NamespacedId ItemId,
    NamespacedId AttachmentSlot,
    Asset? Asset,
    bool Remove
)
{
    public NamespacedId ItemId { get; } = ItemId;
    public NamespacedId AttachmentSlot { get; } = AttachmentSlot;
    public Asset? Asset { get; } = Asset;
    public bool Remove { get; } = Remove;
}

/// <summary>
/// Immutable snapshot of an edited item's format, pack root handle, and owned attachment assets (C08).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ItemAssets(
    NamespacedId ItemId,
    GoodsFormat Format,
    NamespacedId PackRoot,
    IReadOnlyList<Asset> Attachments
)
{
    public NamespacedId ItemId { get; } = ItemId;
    public GoodsFormat Format { get; } = Format;
    public NamespacedId PackRoot { get; } = PackRoot;
    public IReadOnlyList<Asset> Attachments { get; } = SnapshotList.Copy(Attachments);
}

/// <summary>
/// Provides a typed cross-mod item authoring editor surface with tabs, save/recycle stages, and attachments (C08).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches and <c>Traverse</c> reflection against
/// peer plugins' <c>MakerScreen.Build</c>, <c>ShowFormat</c>, <c>Item.Save</c>, <c>Item.Recycle</c>,
/// and private maker widgets when adding editor tabs or coupling media attachments to items.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.EditorAdapter</c>. Accepts provider registration with
/// typed tab, format, selection, attachment slot, and picker capabilities; stages attachment copies
/// atomically, publishes on commit, and deletes only owner-scoped files on recycle; prefers direct
/// provider participation; for opt-in, version-verified legacy editor providers binds open delegates
/// once at startup or reports <see cref="PortStatus.Unavailable"/> cleanly; and never invokes a
/// foreign plugin by reflection on the hot path.</para>
/// </remarks>
public interface IItemEditor
{
    /// <summary>Registry of mod-contributed editor tabs and attachment panels (C08).</summary>
    IContentRegistry<EditorPanel> Panels { get; }

    /// <summary>Emitted across draft change, format switch, before/after save, failure, and recycle stages (C08).</summary>
    IEventSource<EditStage> Stages { get; }

    /// <summary>Stages an owner-scoped attachment addition, update, or removal on an item (C08).</summary>
    ICommand<AttachmentEdit> Stage { get; }

    /// <summary>Queries the format, pack root, and staged/committed attachments of an authored item (C08).</summary>
    IQuery<NamespacedId, ItemAssets> Assets { get; }
}
