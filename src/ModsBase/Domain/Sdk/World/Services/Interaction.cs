using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.World;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ReachInput(Handle Actor, Handle Target, float Distance)
{
    public Handle Actor { get; } = Actor;
    public Handle Target { get; } = Target;
    public float Distance { get; } = Distance;
}

public interface IPlayer
{
    IQuery<Handle, IReadOnlyList<Item>> Hands { get; }
    IDecorators<ReachInput, float> Reach { get; }
    IEventSource<Intent> Picking { get; }
    IEventSource<Change> Dropped { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct ActionSpec(TextRef Label, NamespacedId Binding, NamespacedId Handler)
{
    public TextRef Label { get; } = Label;
    public NamespacedId Binding { get; } = Binding;
    public NamespacedId Handler { get; } = Handler;
}

public interface IInteraction
{
    IContentRegistry<ActionSpec> Actions { get; }
    IQuery<Handle, Handle> Focus { get; }
    IEventSource<Intent> Using { get; }
    IEventSource<Change> Used { get; }
}

public interface IInspection
{
    IQuery<WorldKey, Handle> Current { get; }
    ILeaseBroker<Handle, float> FieldOfView { get; }
    IEventSource<Intent> Beginning { get; }
    IEventSource<Change> Ended { get; }
}
