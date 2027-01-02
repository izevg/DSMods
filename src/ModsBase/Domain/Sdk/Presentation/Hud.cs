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

/// <summary>
/// Registers HUD widgets, dispatches toast notifications, and observes HUD layout refreshes.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>HsUIRoot</c> HUD element injection and custom
/// toast helpers across utility and economy mods.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.HudAdapter</c>. Mounts registered widgets into typed HUD
/// anchors on root build, releases owner widgets atomically on root teardown, and queues
/// notifications without mutating private UI Toolkit hierarchies.</para>
/// </remarks>
public interface IHud
{
    /// <summary>Registry of anchored HUD widget specifications.</summary>
    IContentRegistry<WidgetSpec> Widgets { get; }

    /// <summary>Displays a timed toast notification on the HUD.</summary>
    ICommand<Notice> Notify { get; }

    /// <summary>Emitted when the HUD layout refreshes or rebuilds.</summary>
    IEventSource<Change> Updated { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Report(int Day, int Sales, long RevenueYen)
{
    public int Day { get; } = Day;
    public int Sales { get; } = Sales;
    public long RevenueYen { get; } = RevenueYen;
}

/// <summary>
/// Queries end-of-day shop report summaries and decorates displayed report lines.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Appends custom breakdown lines to the end-of-day report without
/// patching UI Toolkit summary builders directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ReportsAdapter</c>. Reads revisioned daily report models
/// once per day close and projects decorated <see cref="TextRef"/> lines cleanly into the summary view.</para>
/// </remarks>
public interface IReports
{
    /// <summary>Queries the active daily report summary.</summary>
    IQuery<WorldKey, Report> Day { get; }

    /// <summary>Decorates the summary lines rendered on the daily report.</summary>
    IDecorators<Report, IReadOnlyList<TextRef>> Lines { get; }

    /// <summary>Emitted when the daily report screen closes.</summary>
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

/// <summary>
/// Registers speech bubble barks, triggers actor utterances, and decorates speech selection.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony postfixes on <c>BubbleSource.get_Bubbles</c> for
/// custom NPC and collector speech lines.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SpeechAdapter</c>. Validates speaker handle generation
/// via <see cref="World.IEntityIndex"/> before emitting bubbles, projects registered barks without
/// mutating native lists in place, and cleans up queued speech on actor despawn.</para>
/// </remarks>
public interface ISpeech
{
    /// <summary>Registry of speech bubble bark specifications.</summary>
    IContentRegistry<BarkSpec> Barks { get; }

    /// <summary>Requests a speech bubble utterance on an actor handle.</summary>
    ICommand<Utterance> Say { get; }

    /// <summary>Decorates the bark cue chosen for an actor utterance.</summary>
    IDecorators<Utterance, NamespacedId> Select { get; }
}
