using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

[StructLayout(LayoutKind.Auto)]
public readonly record struct BindingSpec(
    TextRef Label,
    NamespacedId Scope,
    string Key,
    NamespacedId? Button
)
{
    public TextRef Label { get; } = Label;
    public NamespacedId Scope { get; } = Scope;
    public string Key { get; } = Key ?? string.Empty;
    public NamespacedId? Button { get; } = Button;
}

public interface IKeyBindings
{
    IContentRegistry<BindingSpec> Commands { get; }
    IQuery<NamespacedId, bool> Held { get; }
    IEventSource<Change> Pressed { get; }
    IEventSource<Intent> Rebinding { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct NavInput(
    Handle Current,
    Vector2 Direction,
    IReadOnlyList<Handle> Targets
)
{
    public Handle Current { get; } = Current;
    public Vector2 Direction { get; } = Direction;
    public IReadOnlyList<Handle> Targets { get; } = SnapshotList.Copy(Targets);
}

public interface IGamepad
{
    IQuery<WorldKey, Handle> Focus { get; }
    IDecorators<NavInput, Handle> Navigate { get; }
    ILeaseBroker<Handle, NamespacedId> Capture { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct OptionSpec(
    TextRef Name,
    NamespacedId Group,
    IReadOnlyList<NamespacedId> Values
)
{
    public TextRef Name { get; } = Name;
    public NamespacedId Group { get; } = Group;
    public IReadOnlyList<NamespacedId> Values { get; } = SnapshotList.Copy(Values);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct OptionValue(NamespacedId Key, NamespacedId Value)
{
    public NamespacedId Key { get; } = Key;
    public NamespacedId Value { get; } = Value;
}

public interface ISettings
{
    IContentRegistry<OptionSpec> Options { get; }
    ICommand<OptionValue> Set { get; }
    IEventSource<Change> Applied { get; }
}
