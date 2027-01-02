using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults;

/// <summary>
/// Registers all 94 default fail-closed (<see cref="Domain.Sdk.PortStatus.Unavailable"/>) SDK port providers.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: In v0.2.0, host adapters under
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.*</c> selectively replace individual defaults via
/// <see cref="ServiceRegistry.RegisterActive{T}"/> after verifying publicized game assembly signatures;
/// any unverified or optional capability remains bound to these immutable no-op defaults.
/// </remarks>
internal static class DefaultPorts
{
    internal static void Register(ServiceRegistry services)
    {
        RegisterContent(services);
        RegisterExtras(services);
        RegisterShop(services);
        RegisterWorld(services);
        RegisterPresentation(services);
        RegisterEngine(services);
    }

    private static void RegisterContent(ServiceRegistry services)
    {
        CatalogDefaults.Register(services);
        InteriorDefaults.Register(services);
        NarrativeDefaults.Register(services);
        MediaDefaults.Register(services);
        CharactersDefaults.Register(services);
        LiveContentDefaults.Register(services);
    }

    private static void RegisterExtras(ServiceRegistry services)
    {
        GachaDefaults.Register(services);
        CardsDefaults.Register(services);
        ComputerDefaults.Register(services);
        AchievementsDefaults.Register(services);
    }

    private static void RegisterShop(ServiceRegistry services)
    {
        EconomyDefaults.Register(services);
        OperationsDefaults.Register(services);
        CheckoutDefaults.Register(services);
        InventoryDefaults.Register(services);
        SalesHistoryDefaults.Register(services);
    }

    private static void RegisterWorld(ServiceRegistry services)
    {
        PeopleDefaults.Register(services);
        NavigationDefaults.Register(services);
        MaintenanceDefaults.Register(services);
        InteractionDefaults.Register(services);
        EnvironmentDefaults.Register(services);
        PersistenceDefaults.Register(services);
        EntitiesDefaults.Register(services);
    }

    private static void RegisterPresentation(ServiceRegistry services)
    {
        ScreensDefaults.Register(services);
        HudDefaults.Register(services);
        InputDefaults.Register(services);
        FeaturesDefaults.Register(services);
    }

    private static void RegisterEngine(ServiceRegistry services)
    {
        RenderingDefaults.Register(services);
        DiagnosticsDefaults.Register(services);
        SurfacesDefaults.Register(services);
    }
}
