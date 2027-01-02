using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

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
