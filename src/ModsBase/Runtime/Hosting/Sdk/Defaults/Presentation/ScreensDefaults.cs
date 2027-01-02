using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;

internal sealed class ScreensDefaults : IScreens, IPanels, IPcApps, IGuides
{
    private static readonly ScreensDefaults Instance = new();

    private ScreensDefaults() { }

    IContentRegistry<ScreenSpec> IScreens.Screens => Unavailable.Registry<ScreenSpec>();
    ICommand<NamespacedId> IScreens.Show => Unavailable.Command<NamespacedId>();
    IEventSource<Intent> IScreens.Opening => Unavailable.Events<Intent>();
    IEventSource<Change> IScreens.Closed => Unavailable.Events<Change>();

    IContentRegistry<PanelSpec> IPanels.Panels => Unavailable.Registry<PanelSpec>();
    ILeaseBroker<Handle, float> IPanels.Scale => Unavailable.Leases<float>();
    IEventSource<Change> IPanels.Rebuilt => Unavailable.Events<Change>();

    IContentRegistry<AppSpec> IPcApps.Apps => Unavailable.Registry<AppSpec>();
    ICommand<NamespacedId> IPcApps.Open => Unavailable.Command<NamespacedId>();
    IEventSource<Change> IPcApps.TabChanged => Unavailable.Events<Change>();
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IPcApps.Desktop =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();

    IContentRegistry<GuideSpec> IGuides.Steps => Unavailable.Registry<GuideSpec>();
    IQuery<WorldKey, NamespacedId> IGuides.Active => Unavailable.Query<WorldKey, NamespacedId>();
    IEventSource<Change> IGuides.Advanced => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IScreens>("screens", Instance);
        services.RegisterDefault<IPanels>("panels", Instance);
        services.RegisterDefault<IPcApps>("pcapps", Instance);
        services.RegisterDefault<IGuides>("guides", Instance);
    }
}
