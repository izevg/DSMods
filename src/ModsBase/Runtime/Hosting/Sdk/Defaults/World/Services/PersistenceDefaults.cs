using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.World;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.World;

/// <summary>
/// Default fail-closed no-op provider for <see cref="ISaveLifecycle"/> (B06),
/// <see cref="IModSaveStore"/>, and <see cref="IWorldLifecycle"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SaveAdapter</c> (emitting all eight <see cref="SaveStage"/>
/// phases paired with generation-checked <see cref="IModSaveStore"/> blocks and confirmed slot deletion),
/// <c>ModSaveStoreAdapter</c>, and <c>WorldLifecycleAdapter</c>.
/// </remarks>
internal sealed class PersistenceDefaults : ISaveLifecycle, IModSaveStore, IWorldLifecycle
{
    private static readonly PersistenceDefaults Instance = new();

    private PersistenceDefaults() { }

    IQuery<WorldKey, SaveView> ISaveLifecycle.Slot => Unavailable.Query<WorldKey, SaveView>();
    IEventSource<Change> ISaveLifecycle.Capturing => Unavailable.Events<Change>();
    IEventSource<Change> ISaveLifecycle.Committed => Unavailable.Events<Change>();
    IEventSource<Change> ISaveLifecycle.Loaded => Unavailable.Events<Change>();
    IEventSource<SavePhase> ISaveLifecycle.Transition => Unavailable.Events<SavePhase>();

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
