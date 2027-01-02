using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Extras;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SeriesSpec(TextRef Title, IReadOnlyList<Weight> Prizes)
{
    public TextRef Title { get; } = Title;
    public IReadOnlyList<Weight> Prizes { get; } = SnapshotList.Copy(Prizes);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PrizeSpec(TextRef Name, Asset Model, NamespacedId Rarity)
{
    public TextRef Name { get; } = Name;
    public Asset Model { get; } = Model;
    public NamespacedId Rarity { get; } = Rarity;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MachineSpec(NamespacedId Series, int CostYen, int Capacity)
{
    public NamespacedId Series { get; } = Series;
    public int CostYen { get; } = CostYen;
    public int Capacity { get; } = Capacity;
}

public interface IGachaCatalog
{
    IContentRegistry<SeriesSpec> Series { get; }
    IContentRegistry<PrizeSpec> Items { get; }
    IContentRegistry<MachineSpec> Machines { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RollInput(Handle Machine, NamespacedId Series, int Remaining)
{
    public Handle Machine { get; } = Machine;
    public NamespacedId Series { get; } = Series;
    public int Remaining { get; } = Remaining;
}

public interface IGachaPlay
{
    IQuery<Handle, int> Stock { get; }
    IDecorators<RollInput, IReadOnlyList<Weight>> Drops { get; }
    IEventSource<Intent> Rolling { get; }
    IEventSource<Change> Revealed { get; }
}

public interface IGachaPanel
{
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Offers { get; }
    IEventSource<Change> Screen { get; }
}
