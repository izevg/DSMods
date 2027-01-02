using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IModAchievements"/>, <see cref="IGameFacts"/>,
/// and <see cref="ISteamStatus"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ModAchievementsAdapter</c>, <c>GameFactsAdapter</c>, and
/// <c>SteamStatusAdapter</c> keeping mod milestones scoped to <see cref="Domain.Sdk.World.IModSaveStore"/>
/// and failing closed when Steam is unavailable.
/// </remarks>
internal sealed class AchievementsDefaults : IModAchievements, IGameFacts, ISteamStatus
{
    private static readonly AchievementsDefaults Instance = new();

    private AchievementsDefaults() { }

    IContentRegistry<AchievementSpec> IModAchievements.Definitions =>
        Unavailable.Registry<AchievementSpec>();
    ICommand<Progress> IModAchievements.Report => Unavailable.Command<Progress>();
    IEventSource<Change> IModAchievements.Unlocked => Unavailable.Events<Change>();

    IQuery<NamespacedId, long> IGameFacts.Facts => Unavailable.Query<NamespacedId, long>();
    IEventSource<Change> IGameFacts.Sampled => Unavailable.Events<Change>();

    IQuery<WorldKey, bool> ISteamStatus.Available => Unavailable.Query<WorldKey, bool>();
    IQuery<NamespacedId, bool> ISteamStatus.Observed => Unavailable.Query<NamespacedId, bool>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IModAchievements>("modachievements", Instance);
        services.RegisterDefault<IGameFacts>("gamefacts", Instance);
        services.RegisterDefault<ISteamStatus>("steamstatus", Instance);
    }
}
