using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ProductSpec(
    TextRef Title,
    TextRef Circle,
    GoodsFormat Format,
    int Heat,
    int PriceYen,
    int WholesaleYen,
    IReadOnlyList<NamespacedId> Tags,
    int Quality,
    int Hype,
    bool Limited,
    NamespacedId Distributor,
    NamespacedId Presentation
)
{
    public TextRef Title { get; } = Title;
    public TextRef Circle { get; } = Circle;
    public GoodsFormat Format { get; } = Format;
    public int Heat { get; } = Heat;
    public int PriceYen { get; } = PriceYen;
    public int WholesaleYen { get; } = WholesaleYen;
    public IReadOnlyList<NamespacedId> Tags { get; } = SnapshotList.Copy(Tags);
    public int Quality { get; } = Quality;
    public int Hype { get; } = Hype;
    public bool Limited { get; } = Limited;
    public NamespacedId Distributor { get; } = Distributor;
    public NamespacedId Presentation { get; } = Presentation;
}

/// <summary>
/// Registers and queries typed product definitions across shipping and mod-authored items.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces raw <c>CatalogueHooks.Extenders</c>, <c>ShopWorld.Extra</c>,
/// and direct <c>Catalogue.byId</c> lookups for custom products and one-offs.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ProductCatalogAdapter</c>. Projects frozen
/// <c>RegistryHub</c> definitions in deterministic owner order once per profile via publicized
/// catalogue accessors; live in-place edits and withdrawals route through <see cref="ILiveCatalog"/>
/// without unfreezing startup registries. Zero hot-path reflection or boxing; fail closed on schema mismatch.</para>
/// </remarks>
public interface IProductCatalog
{
    /// <summary>Registry of startup product definitions.</summary>
    IContentRegistry<ProductSpec> Products { get; }

    /// <summary>Looks up a product definition by namespaced identifier.</summary>
    IQuery<NamespacedId, ProductSpec> Find { get; }

    /// <summary>Emitted when catalogue revisions change.</summary>
    IEventSource<Change> Changed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ProductArt(
    Asset Cover,
    Asset? Skin,
    Asset? Model,
    NamespacedId? Packaging,
    Vector3 Size
)
{
    public Asset Cover { get; } = Cover;
    public Asset? Skin { get; } = Skin;
    public Asset? Model { get; } = Model;
    public NamespacedId? Packaging { get; } = Packaging;
    public Vector3 Size { get; } = Size;
}

/// <summary>
/// Ownership policy for textures resolved by <see cref="IProductArt.Print"/>.
/// </summary>
public enum TextureOwnership
{
    /// <summary>Texture is shared and managed by the host cache.</summary>
    Shared = 0,

    /// <summary>Texture is caller-owned and disposed when the caller releases it.</summary>
    Owned = 1,
}

/// <summary>
/// Request payload for decorating book page or spread printing (B15).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PageRequest(
    NamespacedId Product,
    int PageIndex,
    bool Spread,
    int MaxPixels,
    TextureOwnership Ownership
)
{
    public NamespacedId Product { get; } = Product;
    public int PageIndex { get; } = PageIndex;
    public bool Spread { get; } = Spread;
    public int MaxPixels { get; } = MaxPixels;
    public TextureOwnership Ownership { get; } = Ownership;
}

/// <summary>
/// Decorated page print resolution returning source asset, UV crop, and cache ownership (B15).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PagePlan(Asset? Source, Vector4 UvCrop, TextureOwnership Ownership)
{
    public Asset? Source { get; } = Source;
    public Vector4 UvCrop { get; } = UvCrop;
    public TextureOwnership Ownership { get; } = Ownership;
}

/// <summary>
/// Request payload for decorating product look dressing and sticker visibility (B15).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LookRequest(
    NamespacedId Product,
    int Variant,
    bool WithSticker,
    bool Bare
)
{
    public NamespacedId Product { get; } = Product;
    public int Variant { get; } = Variant;
    public bool WithSticker { get; } = WithSticker;
    public bool Bare { get; } = Bare;
}

/// <summary>
/// Decorated product appearance plan specifying sticker suppression, surface recipe, and sample assets (B15).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LookPlan(
    bool ShowSticker,
    NamespacedId? SurfaceRecipe,
    IReadOnlyList<Asset> Samples
)
{
    public bool ShowSticker { get; } = ShowSticker;
    public NamespacedId? SurfaceRecipe { get; } = SurfaceRecipe;
    public IReadOnlyList<Asset> Samples { get; } = SnapshotList.Copy(Samples);
}

/// <summary>
/// Governs product artwork presentations, bounds, page/spread printing, and look dressing.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>BookPrinter.Print</c>,
/// <c>BookPrinter.ArtRect</c>, <c>MockProducts.LoadTexture</c>, <c>MockProducts.LoadTextureOwned</c>,
/// and <c>Product.SetLook</c> for custom covers, spreads, UV crops, and sticker suppression.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ProductArtAdapter</c>. Reads <c>BookPrinter.samples</c>,
/// page side, spread, ownership, size limit, wrap, and variant through compiled publicized accessors.
/// Applies <see cref="Print"/> and <see cref="Dress"/> before <c>Print</c>/<c>SetLook</c> and at
/// <c>ArtRect</c> or texture return while strictly preserving caller texture ownership. Evicts
/// cached samples on <see cref="ILiveCatalog"/> publication; zero hot-path reflection.</para>
/// </remarks>
public interface IProductArt
{
    /// <summary>Registry of static product visual presentations.</summary>
    IContentRegistry<ProductArt> Presentations { get; }

    /// <summary>Queries physical bounds of a product item.</summary>
    IQuery<Item, Area> Bounds { get; }

    /// <summary>Decorates page and spread printing resolution (B15).</summary>
    IDecorators<PageRequest, PagePlan> Print { get; }

    /// <summary>Decorates product look dressing, sticker visibility, and surface bindings (B15).</summary>
    IDecorators<LookRequest, LookPlan> Dress { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct AssetSpec(
    string RelativeName,
    string MediaType,
    long Length,
    string Digest
)
{
    public string RelativeName { get; } = RelativeName ?? string.Empty;
    public string MediaType { get; } = MediaType ?? string.Empty;
    public long Length { get; } = Length;
    public string Digest { get; } = Digest ?? string.Empty;
}

/// <summary>
/// Registers and retains typed media descriptors for mod-supplied textures, meshes, audio, and video.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc file reads and unmanaged texture caches across
/// content mods without exposing raw Unity asset handles.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.AssetCatalogAdapter</c>. Validates digests and scoped
/// ownership at registration, retains decoded resources via <see cref="Retain"/> leases, and retires
/// backing Unity assets atomically once all leases release. Zero runtime AppDomain scanning.</para>
/// </remarks>
public interface IAssetCatalog
{
    /// <summary>Registry of validated media asset specifications.</summary>
    IContentRegistry<AssetSpec> Assets { get; }

    /// <summary>Leases retention of a decoded asset handle until disposed.</summary>
    ILeaseBroker<Handle, Asset> Retain { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ArtSpec(Asset Image, TextRef Title, NamespacedId Unlock)
{
    public Asset Image { get; } = Image;
    public TextRef Title { get; } = Title;
    public NamespacedId Unlock { get; } = Unlock;
}

/// <summary>
/// Registers unlockable gallery artwork and queries visible gallery entries per world epoch.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Allows mods to contribute collectible gallery plates without
/// mutating private UI arrays.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ArtGalleryAdapter</c>. Binds frozen artwork entries to
/// the native gallery model at profile attach and snapshots visibility per world generation.</para>
/// </remarks>
public interface IArtGallery
{
    /// <summary>Registry of gallery artwork entries.</summary>
    IContentRegistry<ArtSpec> Artwork { get; }

    /// <summary>Queries currently unlocked and visible artwork IDs.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Visible { get; }
}
