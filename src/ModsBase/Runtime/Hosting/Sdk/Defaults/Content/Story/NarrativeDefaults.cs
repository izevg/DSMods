using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IStories"/>, <see cref="IDialogues"/>,
/// <see cref="IRomances"/>, and <see cref="ICinematics"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StoriesAdapter</c>, <c>DialoguesAdapter</c>,
/// <c>RomancesAdapter</c>, and <c>CinematicsAdapter</c> projecting frozen narrative graphs once at
/// profile attach with validated branch targets and teardown-safe cinematic playback.
/// </remarks>
internal sealed class NarrativeDefaults : IStories, IDialogues, IRomances, ICinematics
{
    private static readonly NarrativeDefaults Instance = new();

    private NarrativeDefaults() { }

    IContentRegistry<StorySpec> IStories.Stories => Unavailable.Registry<StorySpec>();
    IContentRegistry<StoryNodeSpec> IStories.Nodes => Unavailable.Registry<StoryNodeSpec>();
    IDecorators<BranchInput, NamespacedId> IStories.Branch =>
        Unavailable.Decorators<BranchInput, NamespacedId>();
    IEventSource<Change> IStories.Entered => Unavailable.Events<Change>();

    IContentRegistry<SpeakerSpec> IDialogues.Speakers => Unavailable.Registry<SpeakerSpec>();
    IContentRegistry<LineSpec> IDialogues.Lines => Unavailable.Registry<LineSpec>();
    IEventSource<Intent> IDialogues.Starting => Unavailable.Events<Intent>();
    IQuery<WorldKey, NamespacedId> IDialogues.Current =>
        Unavailable.Query<WorldKey, NamespacedId>();

    IContentRegistry<RouteSpec> IRomances.Routes => Unavailable.Registry<RouteSpec>();
    IQuery<NamespacedId, int> IRomances.Bond => Unavailable.Query<NamespacedId, int>();
    IDecorators<GiftInput, int> IRomances.Gift => Unavailable.Decorators<GiftInput, int>();
    IEventSource<Change> IRomances.Progress => Unavailable.Events<Change>();

    IContentRegistry<ClipSpec> ICinematics.Clips => Unavailable.Registry<ClipSpec>();
    ICommand<ClipRequest> ICinematics.Play => Unavailable.Command<ClipRequest>();
    IEventSource<Change> ICinematics.Finished => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IStories>("stories", Instance);
        services.RegisterDefault<IDialogues>("dialogues", Instance);
        services.RegisterDefault<IRomances>("romances", Instance);
        services.RegisterDefault<ICinematics>("cinematics", Instance);
    }
}
