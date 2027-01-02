using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct FurnitureSpec(
    TextRef Title,
    Asset Model,
    Area Footprint,
    int PriceYen,
    NamespacedId Category
)
{
    public TextRef Title { get; } = Title;
    public Asset Model { get; } = Model;
    public Area Footprint { get; } = Footprint;
    public int PriceYen { get; } = PriceYen;
    public NamespacedId Category { get; } = Category;
}

/// <summary>
/// Compiled structural recipe for custom fixtures, colliders, thumbnails, and placement caps (B16).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct FixtureRecipe(
    NamespacedId Furniture,
    Asset Prefab,
    Asset Thumbnail,
    Area Collider,
    NamespacedId Anchor,
    int MaxPerShop,
    IReadOnlyList<NamespacedId> SurfaceSlots
)
{
    public NamespacedId Furniture { get; } = Furniture;
    public Asset Prefab { get; } = Prefab;
    public Asset Thumbnail { get; } = Thumbnail;
    public Area Collider { get; } = Collider;
    public NamespacedId Anchor { get; } = Anchor;
    public int MaxPerShop { get; } = MaxPerShop;
    public IReadOnlyList<NamespacedId> SurfaceSlots { get; } = SnapshotList.Copy(SurfaceSlots);
}

/// <summary>
/// Context passed to <see cref="IFurnitureCatalog.CanBuy"/> when evaluating fixture purchase rules (B16).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct FixturePurchase(
    WorldKey World,
    NamespacedId Furniture,
    int PlacedCount,
    long BalanceYen
)
{
    public WorldKey World { get; } = World;
    public NamespacedId Furniture { get; } = Furniture;
    public int PlacedCount { get; } = PlacedCount;
    public long BalanceYen { get; } = BalanceYen;
}

/// <summary>
/// Eligibility decision returned by furniture and decor purchase pipelines (B16, B17).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PurchaseRule(bool Allowed, TextRef Reason)
{
    public bool Allowed { get; } = Allowed;
    public TextRef Reason { get; } = Reason;
}

/// <summary>
/// Registers shop furniture definitions, compiled fixture recipes, and purchase eligibility rules.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>FurnitureCatalog.Parse</c>,
/// <c>DepthConfig.Prefab</c>, <c>DepthHub.Picture</c>, and <c>FurnitureShop.OnePerShop</c> for
/// custom display cases, decorations, colliders, and per-shop purchase limits.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.FurnitureAdapter</c>. Compiles typed part, material,
/// thumbnail, collision, anchor, and limit descriptors once at startup; registers definitions,
/// <c>DepthConfig</c> units, and pictures consistently; counts placed fixtures from the live index
/// before evaluating <see cref="CanBuy"/>; and notifies topology on build, move, and retirement.</para>
/// </remarks>
public interface IFurnitureCatalog
{
    /// <summary>Registry of static furniture catalog specifications.</summary>
    IContentRegistry<FurnitureSpec> Furniture { get; }

    /// <summary>Queries currently offered furniture IDs in the shop.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Offers { get; }

    /// <summary>Registry of compiled fixture prefab, collider, thumbnail, and limit recipes (B16).</summary>
    IContentRegistry<FixtureRecipe> Recipes { get; }

    /// <summary>Decorates purchase eligibility and localized denial reasons for fixtures (B16).</summary>
    IDecorators<FixturePurchase, PurchaseRule> CanBuy { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FixtureView(
    NamespacedId Furniture,
    Pose Pose,
    NamespacedId Room,
    long Revision
)
{
    public NamespacedId Furniture { get; } = Furniture;
    public Pose Pose { get; } = Pose;
    public NamespacedId Room { get; } = Room;
    public long Revision { get; } = Revision;
}

/// <summary>
/// Queries placed shop fixtures and emits fixture mutation intents and post-change notifications.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces scene scans for placed racks, counters, and showcases
/// and direct hooks on fixture placement or movement.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.FixturesAdapter</c>. Maintains a generation-checked
/// handle table indexed by <c>FixtureRegistry</c> lifecycle callbacks and emits immutable
/// <see cref="Changing"/> and <see cref="Changed"/> events without hot-path scene searches.</para>
/// </remarks>
public interface IFixtures
{
    /// <summary>Queries the placed fixture metadata at a handle.</summary>
    IQuery<Handle, FixtureView> At { get; }

    /// <summary>Cancellable event emitted before a fixture moves or changes.</summary>
    IEventSource<Intent> Changing { get; }

    /// <summary>Emitted after a fixture placement, move, or removal commits.</summary>
    IEventSource<Change> Changed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FinishSpec(
    TextRef Name,
    Asset Surface,
    NamespacedId Room,
    int PriceYen
)
{
    public TextRef Name { get; } = Name;
    public Asset Surface { get; } = Surface;
    public NamespacedId Room { get; } = Room;
    public int PriceYen { get; } = PriceYen;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct FinishPick(Handle Room, NamespacedId Finish)
{
    public Handle Room { get; } = Room;
    public NamespacedId Finish { get; } = Finish;
}

/// <summary>
/// Maps a finish definition to a concrete room slot, swatch asset, and surface recipe (B17).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct FinishVariant(
    NamespacedId Finish,
    NamespacedId Room,
    int SlotIndex,
    Asset Swatch,
    NamespacedId SurfaceRecipe
)
{
    public NamespacedId Finish { get; } = Finish;
    public NamespacedId Room { get; } = Room;
    public int SlotIndex { get; } = SlotIndex;
    public Asset Swatch { get; } = Swatch;
    public NamespacedId SurfaceRecipe { get; } = SurfaceRecipe;
}

/// <summary>
/// Registers room finishes, per-surface variants, swatches, and decor purchase eligibility.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>InteriorCatalog.Get</c>/<c>Of</c>,
/// <c>InteriorModel.Finishes</c>, <c>InteriorShop.CanBuy</c>, <c>InteriorWorld.Apply</c>, and
/// <c>DepthPcScreen.Swatch</c> for custom floor and wall finishes including upstairs slots.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.DecorAdapter</c>. Resolves <c>Get</c>/<c>Of</c>,
/// <c>InteriorModel.Finishes</c>, swatches, and <see cref="CanBuy"/> from one typed room/surface
/// map. Translates <c>InteriorWorld.loaded</c> and slot indices once, applies scoped
/// <see cref="Engine.ISurfaceStyles"/> overrides, and restores baselines atomically on room change.</para>
/// </remarks>
public interface IDecorCatalog
{
    /// <summary>Registry of floor and wall finish definitions.</summary>
    IContentRegistry<FinishSpec> Finishes { get; }

    /// <summary>Applies a selected finish to a room handle.</summary>
    ICommand<FinishPick> Select { get; }

    /// <summary>Queries room identifiers available for interior finishes.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Rooms { get; }

    /// <summary>Registry of per-room surface variants and swatch bindings (B17).</summary>
    IContentRegistry<FinishVariant> Variants { get; }

    /// <summary>Decorates purchase eligibility for room finish selections (B17).</summary>
    IDecorators<FinishPick, PurchaseRule> CanBuy { get; }
}
