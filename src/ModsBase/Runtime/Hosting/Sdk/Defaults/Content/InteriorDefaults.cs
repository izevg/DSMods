using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IFurnitureCatalog"/> (B16),
/// <see cref="IFixtures"/>, and <see cref="IDecorCatalog"/> (B17).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.FurnitureAdapter</c> (compiling fixture recipes, thumbnails,
/// colliders, and per-shop purchase checks), <c>FixturesAdapter</c>, and <c>DecorAdapter</c>
/// (mapping room/surface swatches, <c>InteriorWorld.loaded</c> slots, and scoped surface overrides).
/// </remarks>
internal sealed class InteriorDefaults : IFurnitureCatalog, IFixtures, IDecorCatalog
{
    private static readonly InteriorDefaults Instance = new();

    private InteriorDefaults() { }

    IContentRegistry<FurnitureSpec> IFurnitureCatalog.Furniture =>
        Unavailable.Registry<FurnitureSpec>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IFurnitureCatalog.Offers =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    IContentRegistry<FixtureRecipe> IFurnitureCatalog.Recipes =>
        Unavailable.Registry<FixtureRecipe>();
    IDecorators<FixturePurchase, PurchaseRule> IFurnitureCatalog.CanBuy =>
        Unavailable.Decorators<FixturePurchase, PurchaseRule>();

    IQuery<Handle, FixtureView> IFixtures.At => Unavailable.Query<Handle, FixtureView>();
    IEventSource<Intent> IFixtures.Changing => Unavailable.Events<Intent>();
    IEventSource<Change> IFixtures.Changed => Unavailable.Events<Change>();

    IContentRegistry<FinishSpec> IDecorCatalog.Finishes => Unavailable.Registry<FinishSpec>();
    ICommand<FinishPick> IDecorCatalog.Select => Unavailable.Command<FinishPick>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IDecorCatalog.Rooms =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    IContentRegistry<FinishVariant> IDecorCatalog.Variants => Unavailable.Registry<FinishVariant>();
    IDecorators<FinishPick, PurchaseRule> IDecorCatalog.CanBuy =>
        Unavailable.Decorators<FinishPick, PurchaseRule>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IFurnitureCatalog>("furniturecatalog", Instance);
        services.RegisterDefault<IFixtures>("fixtures", Instance);
        services.RegisterDefault<IDecorCatalog>("decorcatalog", Instance);
    }
}
