using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

internal sealed class PersistenceDefaults : ISaveLifecycle, IModSaveStore, IWorldLifecycle
{
    private static readonly PersistenceDefaults Instance = new();

    private PersistenceDefaults() { }

    IQuery<WorldKey, SaveView> ISaveLifecycle.Slot => Unavailable.Query<WorldKey, SaveView>();
    IEventSource<Change> ISaveLifecycle.Capturing => Unavailable.Events<Change>();
    IEventSource<Change> ISaveLifecycle.Committed => Unavailable.Events<Change>();
    IEventSource<Change> ISaveLifecycle.Loaded => Unavailable.Events<Change>();

    IQuery<NamespacedId, SaveBlockData> IModSaveStore.Read =>
        Unavailable.Query<NamespacedId, SaveBlockData>();
    ICommand<SaveBlockData> IModSaveStore.Stage => Unavailable.Command<SaveBlockData>();
    IDecorators<SaveBlockData, BinaryBlock> IModSaveStore.Serialize =>
        Unavailable.Decorators<SaveBlockData, BinaryBlock>();
    IDecorators<SaveBlockData, SaveBlockData> IModSaveStore.Migrate =>
        Unavailable.Decorators<SaveBlockData, SaveBlockData>();

    IQuery<WorldKey, bool> IWorldLifecycle.Active => Unavailable.Query<WorldKey, bool>();
    IEventSource<Change> IWorldLifecycle.Attached => Unavailable.Events<Change>();
    IEventSource<Change> IWorldLifecycle.Detached => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<ISaveLifecycle>("savelifecycle", Instance);
        services.RegisterDefault<IModSaveStore>("modsavestore", Instance);
        services.RegisterDefault<IWorldLifecycle>("worldlifecycle", Instance);
    }
}
