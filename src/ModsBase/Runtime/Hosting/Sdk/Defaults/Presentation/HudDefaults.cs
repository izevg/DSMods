using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;

internal sealed class HudDefaults : IHud, IReports, ISpeech
{
    private static readonly HudDefaults Instance = new();

    private HudDefaults() { }

    IContentRegistry<WidgetSpec> IHud.Widgets => Unavailable.Registry<WidgetSpec>();
    ICommand<Notice> IHud.Notify => Unavailable.Command<Notice>();
    IEventSource<Change> IHud.Updated => Unavailable.Events<Change>();

    IQuery<WorldKey, Report> IReports.Day => Unavailable.Query<WorldKey, Report>();
    IDecorators<Report, IReadOnlyList<TextRef>> IReports.Lines =>
        Unavailable.Decorators<Report, IReadOnlyList<TextRef>>();
    IEventSource<Change> IReports.Closed => Unavailable.Events<Change>();

    IContentRegistry<BarkSpec> ISpeech.Barks => Unavailable.Registry<BarkSpec>();
    ICommand<Utterance> ISpeech.Say => Unavailable.Command<Utterance>();
    IDecorators<Utterance, NamespacedId> ISpeech.Select =>
        Unavailable.Decorators<Utterance, NamespacedId>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IHud>("hud", Instance);
        services.RegisterDefault<IReports>("reports", Instance);
        services.RegisterDefault<ISpeech>("speech", Instance);
    }
}
