using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Extras;

[StructLayout(LayoutKind.Auto)]
public readonly record struct AchievementSpec(
    TextRef Title,
    Asset Icon,
    NamespacedId Fact,
    long Goal
)
{
    public TextRef Title { get; } = Title;
    public Asset Icon { get; } = Icon;
    public NamespacedId Fact { get; } = Fact;
    public long Goal { get; } = Goal;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Progress(NamespacedId Achievement, long Value)
{
    public NamespacedId Achievement { get; } = Achievement;
    public long Value { get; } = Value;
}

/// <summary>
/// Registers mod-authored achievements, reports progress, and observes unlock transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds custom milestone tracking without touching native Steam
/// achievement APIs.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ModAchievementsAdapter</c>. Persists mod achievement
/// progress strictly through <see cref="World.IModSaveStore"/> and never writes to native platform
/// achievement slots.</para>
/// </remarks>
public interface IModAchievements
{
    /// <summary>Registry of mod-authored achievement definitions.</summary>
    IContentRegistry<AchievementSpec> Definitions { get; }

    /// <summary>Reports progress toward a mod achievement.</summary>
    ICommand<Progress> Report { get; }

    /// <summary>Emitted when a mod achievement unlocks.</summary>
    IEventSource<Change> Unlocked { get; }
}

/// <summary>
/// Queries read-only cumulative gameplay statistics and observes fact sampling updates.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Reads sales, customer, and milestone counters without reflecting
/// into private <c>GameState</c> stat dictionaries.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GameFactsAdapter</c>. Exposes immutable typed counter
/// lookups mapped once at attach with zero hot-path allocations.</para>
/// </remarks>
public interface IGameFacts
{
    /// <summary>Queries the numeric value of a named gameplay fact.</summary>
    IQuery<NamespacedId, long> Facts { get; }

    /// <summary>Emitted when gameplay fact counters are sampled.</summary>
    IEventSource<Change> Sampled { get; }
}

/// <summary>
/// Queries read-only Steam platform availability and observed achievement status.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Lets mods inspect platform availability safely on Steam and
/// non-Steam builds without linking Steamworks directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SteamStatusAdapter</c>. Reads host platform state
/// fail-closed (returning unavailable when Steam is absent) with zero direct Steamworks exposure.</para>
/// </remarks>
public interface ISteamStatus
{
    /// <summary>Queries whether Steam integration is active.</summary>
    IQuery<WorldKey, bool> Available { get; }

    /// <summary>Queries whether a named Steam achievement has been observed.</summary>
    IQuery<NamespacedId, bool> Observed { get; }
}
