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

public interface IModAchievements
{
    IContentRegistry<AchievementSpec> Definitions { get; }
    ICommand<Progress> Report { get; }
    IEventSource<Change> Unlocked { get; }
}

public interface IGameFacts
{
    IQuery<NamespacedId, long> Facts { get; }
    IEventSource<Change> Sampled { get; }
}

public interface ISteamStatus
{
    IQuery<WorldKey, bool> Available { get; }
    IQuery<NamespacedId, bool> Observed { get; }
}
