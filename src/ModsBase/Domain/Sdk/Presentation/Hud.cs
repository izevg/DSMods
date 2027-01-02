using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

[StructLayout(LayoutKind.Auto)]
public readonly record struct WidgetSpec(NamespacedId Anchor, NamespacedId View, int Order)
{
    public NamespacedId Anchor { get; } = Anchor;
    public NamespacedId View { get; } = View;
    public int Order { get; } = Order;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Notice(TextRef Message, int Priority, float Seconds)
{
    public TextRef Message { get; } = Message;
    public int Priority { get; } = Priority;
    public float Seconds { get; } = Seconds;
}

public interface IHud
{
    IContentRegistry<WidgetSpec> Widgets { get; }
    ICommand<Notice> Notify { get; }
    IEventSource<Change> Updated { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Report(int Day, int Sales, long RevenueYen)
{
    public int Day { get; } = Day;
    public int Sales { get; } = Sales;
    public long RevenueYen { get; } = RevenueYen;
}

public interface IReports
{
    IQuery<WorldKey, Report> Day { get; }
    IDecorators<Report, IReadOnlyList<TextRef>> Lines { get; }
    IEventSource<Change> Closed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct BarkSpec(NamespacedId Speaker, TextRef Message, NamespacedId? Voice)
{
    public NamespacedId Speaker { get; } = Speaker;
    public TextRef Message { get; } = Message;
    public NamespacedId? Voice { get; } = Voice;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Utterance(Handle Actor, NamespacedId Cue, int Priority)
{
    public Handle Actor { get; } = Actor;
    public NamespacedId Cue { get; } = Cue;
    public int Priority { get; } = Priority;
}

public interface ISpeech
{
    IContentRegistry<BarkSpec> Barks { get; }
    ICommand<Utterance> Say { get; }
    IDecorators<Utterance, NamespacedId> Select { get; }
}
