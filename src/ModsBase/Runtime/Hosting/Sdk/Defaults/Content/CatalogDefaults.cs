using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IProductCatalog"/>, <see cref="IProductArt"/> (B15),
/// <see cref="IAssetCatalog"/>, and <see cref="IArtGallery"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ProductCatalogAdapter</c>,
/// <c>ProductArtAdapter</c> (binding <c>BookPrinter.Print</c>/<c>ArtRect</c>, <c>MockProducts</c> texture
/// ownership, and <c>Product.SetLook</c>), <c>AssetCatalogAdapter</c>, and <c>ArtGalleryAdapter</c>
/// using compile-time publicized accessors and zero hot-path reflection.
/// </remarks>
internal sealed class CatalogDefaults : IProductCatalog, IProductArt, IAssetCatalog, IArtGallery
{
    private static readonly CatalogDefaults Instance = new();

    private CatalogDefaults() { }

    IContentRegistry<ProductSpec> IProductCatalog.Products => Unavailable.Registry<ProductSpec>();
    IQuery<NamespacedId, ProductSpec> IProductCatalog.Find =>
        Unavailable.Query<NamespacedId, ProductSpec>();
    IEventSource<Change> IProductCatalog.Changed => Unavailable.Events<Change>();

    IContentRegistry<ProductArt> IProductArt.Presentations => Unavailable.Registry<ProductArt>();
    IQuery<Item, Area> IProductArt.Bounds => Unavailable.Query<Item, Area>();
    IDecorators<PageRequest, PagePlan> IProductArt.Print =>
        Unavailable.Decorators<PageRequest, PagePlan>();
    IDecorators<LookRequest, LookPlan> IProductArt.Dress =>
        Unavailable.Decorators<LookRequest, LookPlan>();

    IContentRegistry<AssetSpec> IAssetCatalog.Assets => Unavailable.Registry<AssetSpec>();
    ILeaseBroker<Handle, Asset> IAssetCatalog.Retain => Unavailable.Leases<Asset>();

    IContentRegistry<ArtSpec> IArtGallery.Artwork => Unavailable.Registry<ArtSpec>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IArtGallery.Visible =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IProductCatalog>("productcatalog", Instance);
        services.RegisterDefault<IProductArt>("productart", Instance);
        services.RegisterDefault<IAssetCatalog>("assetcatalog", Instance);
        services.RegisterDefault<IArtGallery>("artgallery", Instance);
    }
}
