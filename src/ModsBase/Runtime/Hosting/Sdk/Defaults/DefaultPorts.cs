using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Engine;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Shop;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults;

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
    }

    private static void RegisterWorld(ServiceRegistry services)
    {
        PeopleDefaults.Register(services);
        NavigationDefaults.Register(services);
        MaintenanceDefaults.Register(services);
        InteractionDefaults.Register(services);
        EnvironmentDefaults.Register(services);
        PersistenceDefaults.Register(services);
    }

    private static void RegisterPresentation(ServiceRegistry services)
    {
        ScreensDefaults.Register(services);
        HudDefaults.Register(services);
        InputDefaults.Register(services);
    }

    private static void RegisterEngine(ServiceRegistry services)
    {
        RenderingDefaults.Register(services);
        DiagnosticsDefaults.Register(services);
    }
}
