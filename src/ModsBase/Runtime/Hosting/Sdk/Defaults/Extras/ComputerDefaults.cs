using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;

internal sealed class ComputerDefaults : IPcLibraryCatalog, IMiniGames, IPcGameSessions
{
    private static readonly ComputerDefaults Instance = new();

    private ComputerDefaults() { }

    IContentRegistry<GameSpec> IPcLibraryCatalog.Games => Unavailable.Registry<GameSpec>();
    IContentRegistry<SceneSpec> IPcLibraryCatalog.Scenes => Unavailable.Registry<SceneSpec>();
    IDecorators<SceneSpec, NamespacedId> IPcLibraryCatalog.Branch =>
        Unavailable.Decorators<SceneSpec, NamespacedId>();

    IContentRegistry<MiniSpec> IMiniGames.Games => Unavailable.Registry<MiniSpec>();
    ICommand<MiniInput> IMiniGames.Input => Unavailable.Command<MiniInput>();
    IQuery<Handle, MiniFrame> IMiniGames.Frame => Unavailable.Query<Handle, MiniFrame>();
    IEventSource<Change> IMiniGames.Finished => Unavailable.Events<Change>();

    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IPcGameSessions.Library =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    ICommand<NamespacedId> IPcGameSessions.Launch => Unavailable.Command<NamespacedId>();
    IEventSource<Change> IPcGameSessions.Saved => Unavailable.Events<Change>();
    IQuery<Handle, NamespacedId> IPcGameSessions.Slot => Unavailable.Query<Handle, NamespacedId>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IPcLibraryCatalog>("pclibrarycatalog", Instance);
        services.RegisterDefault<IMiniGames>("minigames", Instance);
        services.RegisterDefault<IPcGameSessions>("pcgamesessions", Instance);
    }
}
