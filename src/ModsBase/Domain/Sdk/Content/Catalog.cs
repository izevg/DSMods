using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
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

public interface IProductCatalog
{
    IContentRegistry<ProductSpec> Products { get; }
    IQuery<NamespacedId, ProductSpec> Find { get; }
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

public interface IProductArt
{
    IContentRegistry<ProductArt> Presentations { get; }
    IQuery<Item, Area> Bounds { get; }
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

public interface IAssetCatalog
{
    IContentRegistry<AssetSpec> Assets { get; }
    ILeaseBroker<Handle, Asset> Retain { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ArtSpec(Asset Image, TextRef Title, NamespacedId Unlock)
{
    public Asset Image { get; } = Image;
    public TextRef Title { get; } = Title;
    public NamespacedId Unlock { get; } = Unlock;
}

public interface IArtGallery
{
    IContentRegistry<ArtSpec> Artwork { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Visible { get; }
}
