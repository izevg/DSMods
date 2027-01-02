using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ScreenSpec(
    TextRef Title,
    NamespacedId Layout,
    NamespacedId Controller,
    bool Modal
)
{
    public TextRef Title { get; } = Title;
    public NamespacedId Layout { get; } = Layout;
    public NamespacedId Controller { get; } = Controller;
    public bool Modal { get; } = Modal;
}

/// <summary>
/// Registers custom modal and full-page screens, requests screen presentation, and observes lifecycle transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces hardcoded synthetic <c>UiScreen</c> integer IDs and
/// reflected <c>HsUIRoot.screens</c> dictionary writes across stash, maker, report, and remote screens.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ScreensAdapter</c>. Allocates conflict-free synthetic
/// screen IDs per owner on <c>HsUIRoot.RegisterScreen</c>, coordinates modal holds through
/// <see cref="IInputFocus"/>, and releases only the owner's registrations on UI root teardown.</para>
/// </remarks>
public interface IScreens
{
    /// <summary>Registry of custom screen specifications.</summary>
    IContentRegistry<ScreenSpec> Screens { get; }

    /// <summary>Requests opening a registered screen by identifier.</summary>
    ICommand<NamespacedId> Show { get; }

    /// <summary>Cancellable event emitted before a screen opens.</summary>
    IEventSource<Intent> Opening { get; }

    /// <summary>Emitted after a screen closes.</summary>
    IEventSource<Change> Closed { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PanelSpec(
    NamespacedId Screen,
    NamespacedId Anchor,
    NamespacedId View,
    int Order
)
{
    public NamespacedId Screen { get; } = Screen;
    public NamespacedId Anchor { get; } = Anchor;
    public NamespacedId View { get; } = View;
    public int Order { get; } = Order;
}

/// <summary>
/// Stable named UI slot catalog where mods mount typed controls without raw visual-tree queries (B05).
/// </summary>
public enum PanelSlot
{
    /// <summary>Primary screen body container.</summary>
    Body = 0,

    /// <summary>Screen footer bar container.</summary>
    Footer = 1,

    /// <summary>Tab strip container.</summary>
    Tabs = 2,

    /// <summary>Staff management shelf-mode row container.</summary>
    StaffRows = 3,

    /// <summary>Inspect screen action button bar.</summary>
    InspectActions = 4,

    /// <summary>Inspect screen primary detail card.</summary>
    InspectCard = 5,

    /// <summary>Inspect screen auxiliary info list.</summary>
    InspectList = 6,

    /// <summary>Item editor tags and metadata section.</summary>
    MakerTags = 7,

    /// <summary>In-world media remote overlay container.</summary>
    Remote = 8,
}

/// <summary>
/// Typed control primitive supported by <see cref="IPanels.Mount"/> (B05).
/// </summary>
public enum PanelControlKind
{
    /// <summary>Static text label.</summary>
    Label = 0,

    /// <summary>Editable text input with placeholder support.</summary>
    TextInput = 1,

    /// <summary>Bounded numeric slider control.</summary>
    Slider = 2,

    /// <summary>Clickable action button.</summary>
    Button = 3,

    /// <summary>Data chart surface.</summary>
    Chart = 4,

    /// <summary>Bound texture or image preview slot.</summary>
    Image = 5,
}

/// <summary>
/// Immutable declarative descriptor for a typed UI control mounted inside a panel slot (B05).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PanelControl(
    NamespacedId Id,
    PanelControlKind Kind,
    TextRef Label,
    TextRef Placeholder,
    double MinValue,
    double MaxValue,
    double Value,
    Asset? Image
)
{
    public NamespacedId Id { get; } = Id;
    public PanelControlKind Kind { get; } = Kind;
    public TextRef Label { get; } = Label;
    public TextRef Placeholder { get; } = Placeholder;
    public double MinValue { get; } = MinValue;
    public double MaxValue { get; } = MaxValue;
    public double Value { get; } = Value;
    public Asset? Image { get; } = Image;
}

/// <summary>
/// Lease payload mounting a group of typed controls into a named native UI slot (B05).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PanelMount(
    PanelSlot Slot,
    NamespacedId View,
    int Order,
    IReadOnlyList<PanelControl> Controls
)
{
    public PanelSlot Slot { get; } = Slot;
    public NamespacedId View { get; } = View;
    public int Order { get; } = Order;
    public IReadOnlyList<PanelControl> Controls { get; } = SnapshotList.Copy(Controls);
}

/// <summary>
/// Immutable event emitted when a user edits or activates a mounted panel control (B05).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ControlChange(
    Handle Panel,
    NamespacedId Control,
    string TextValue,
    double NumericValue,
    bool Committed
)
{
    public Handle Panel { get; } = Panel;
    public NamespacedId Control { get; } = Control;
    public string TextValue { get; } = TextValue ?? string.Empty;
    public double NumericValue { get; } = NumericValue;
    public bool Committed { get; } = Committed;
}

/// <summary>
/// Registers anchored UI panels, mounts typed controls into stable native slots, and observes control edits.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces visual-tree <c>Q</c> queries, parent walks, style-name
/// spoofing, and <c>HsSlider</c> reflection across inspect bars, staff rows, PC screens, and dialogs.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PanelAdapter</c>. Maps every <see cref="PanelSlot"/> to
/// native UI Toolkit containers at screen build via compiled bindings, constructs typed controls
/// directly, caches element handles per root generation, invalidates on rebuild, and detaches all
/// callbacks and elements atomically when a <see cref="Mount"/> lease disposes.</para>
/// </remarks>
public interface IPanels
{
    /// <summary>Registry of static panel anchor specifications.</summary>
    IContentRegistry<PanelSpec> Panels { get; }

    /// <summary>Leases a UI scale override on a target panel handle.</summary>
    ILeaseBroker<Handle, float> Scale { get; }

    /// <summary>Emitted when a UI panel tree rebuilds.</summary>
    IEventSource<Change> Rebuilt { get; }

    /// <summary>Leases a typed control mount inside a stable native <see cref="PanelSlot"/> (B05).</summary>
    ILeaseBroker<Handle, PanelMount> Mount { get; }

    /// <summary>Emitted when a mounted typed control changes or commits a value (B05).</summary>
    IEventSource<ControlChange> Edited { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct AppSpec(TextRef Label, Asset Icon, NamespacedId Screen, int Order)
{
    public TextRef Label { get; } = Label;
    public Asset Icon { get; } = Icon;
    public NamespacedId Screen { get; } = Screen;
    public int Order { get; } = Order;
}

/// <summary>
/// Registers in-world PC desktop applications, launches apps, and observes desktop tab changes.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>PcDesktopScreen.AppScreens</c>,
/// <c>PcApps.IconArt</c>, and manual <c>PcApps.AddExtra</c> icon wiring.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PcAppsAdapter</c>. Adapts <c>PcApps.AddExtra</c> and
/// icon lookup gateways once per profile, preserves deterministic app ordering, and cleans up owner
/// icons on desktop teardown.</para>
/// </remarks>
public interface IPcApps
{
    /// <summary>Registry of PC desktop app definitions.</summary>
    IContentRegistry<AppSpec> Apps { get; }

    /// <summary>Opens a registered PC application by identifier.</summary>
    ICommand<NamespacedId> Open { get; }

    /// <summary>Emitted when the active PC application tab changes.</summary>
    IEventSource<Change> TabChanged { get; }

    /// <summary>Queries the ordered list of app IDs shown on the PC desktop.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Desktop { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct GuideSpec(NamespacedId Target, TextRef Hint, NamespacedId? Next)
{
    public NamespacedId Target { get; } = Target;
    public TextRef Hint { get; } = Hint;
    public NamespacedId? Next { get; } = Next;
}

/// <summary>
/// Registers contextual tutorial guide steps and observes active guide progression.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Adds non-intrusive onboarding hints for mod-added mechanics without
/// patching native tutorial controllers.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GuidesAdapter</c>. Projects frozen guide steps into the
/// native hint tracker and emits immutable progression updates.</para>
/// </remarks>
public interface IGuides
{
    /// <summary>Registry of tutorial guide step specifications.</summary>
    IContentRegistry<GuideSpec> Steps { get; }

    /// <summary>Queries the currently active guide step ID.</summary>
    IQuery<WorldKey, NamespacedId> Active { get; }

    /// <summary>Emitted when the tutorial advances to a new guide step.</summary>
    IEventSource<Change> Advanced { get; }
}
