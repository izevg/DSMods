using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IContentPacks"/> (C07) and <see cref="ILiveCatalog"/> (C09).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PackAdapter</c> (indexing approved pack roots, generated
/// codecs, host media decoders, and off-screen preview rendering) and <c>LiveCatalogAdapter</c>
/// (applying immutable owner overlays, compiled cache evictions, and tombstones without unfreezing
/// startup registries).
/// </remarks>
internal sealed class LiveContentDefaults : IContentPacks, ILiveCatalog
{
    private static readonly LiveContentDefaults Instance = new();

    private LiveContentDefaults() { }

    IContentRegistry<PackSchema> IContentPacks.Schemas => Unavailable.Registry<PackSchema>();
    IQuery<PackFilter, PackView> IContentPacks.Discover =>
        Unavailable.Query<PackFilter, PackView>();
    ICommand<ImportBatch> IContentPacks.Import => Unavailable.Command<ImportBatch>();
    ICommand<PreviewRecipe> IContentPacks.RenderPreview => Unavailable.Command<PreviewRecipe>();
    IEventSource<PackDelta> IContentPacks.Changed => Unavailable.Events<PackDelta>();

    ICommand<CatalogChangeSet> ILiveCatalog.Publish => Unavailable.Command<CatalogChangeSet>();
    IEventSource<CatalogDelta> ILiveCatalog.Applied => Unavailable.Events<CatalogDelta>();
    IQuery<NamespacedId, CatalogRevision> ILiveCatalog.Current =>
        Unavailable.Query<NamespacedId, CatalogRevision>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IContentPacks>("contentpacks", Instance);
        services.RegisterDefault<ILiveCatalog>("livecatalog", Instance);
    }
}
