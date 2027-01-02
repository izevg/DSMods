using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

internal sealed class InteriorDefaults : IFurnitureCatalog, IFixtures, IDecorCatalog
{
    private static readonly InteriorDefaults Instance = new();

    private InteriorDefaults() { }

    IContentRegistry<FurnitureSpec> IFurnitureCatalog.Furniture =>
        Unavailable.Registry<FurnitureSpec>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IFurnitureCatalog.Offers =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();

    IQuery<Handle, FixtureView> IFixtures.At => Unavailable.Query<Handle, FixtureView>();
    IEventSource<Intent> IFixtures.Changing => Unavailable.Events<Intent>();
    IEventSource<Change> IFixtures.Changed => Unavailable.Events<Change>();

    IContentRegistry<FinishSpec> IDecorCatalog.Finishes => Unavailable.Registry<FinishSpec>();
    ICommand<FinishPick> IDecorCatalog.Select => Unavailable.Command<FinishPick>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IDecorCatalog.Rooms =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IFurnitureCatalog>("furniturecatalog", Instance);
        services.RegisterDefault<IFixtures>("fixtures", Instance);
        services.RegisterDefault<IDecorCatalog>("decorcatalog", Instance);
    }
}
