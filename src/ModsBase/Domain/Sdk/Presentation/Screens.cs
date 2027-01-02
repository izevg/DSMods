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

public interface IScreens
{
    IContentRegistry<ScreenSpec> Screens { get; }
    ICommand<NamespacedId> Show { get; }
    IEventSource<Intent> Opening { get; }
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

public interface IPanels
{
    IContentRegistry<PanelSpec> Panels { get; }
    ILeaseBroker<Handle, float> Scale { get; }
    IEventSource<Change> Rebuilt { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct AppSpec(TextRef Label, Asset Icon, NamespacedId Screen, int Order)
{
    public TextRef Label { get; } = Label;
    public Asset Icon { get; } = Icon;
    public NamespacedId Screen { get; } = Screen;
    public int Order { get; } = Order;
}

public interface IPcApps
{
    IContentRegistry<AppSpec> Apps { get; }
    ICommand<NamespacedId> Open { get; }
    IEventSource<Change> TabChanged { get; }
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Desktop { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct GuideSpec(NamespacedId Target, TextRef Hint, NamespacedId? Next)
{
    public NamespacedId Target { get; } = Target;
    public TextRef Hint { get; } = Hint;
    public NamespacedId? Next { get; } = Next;
}

public interface IGuides
{
    IContentRegistry<GuideSpec> Steps { get; }
    IQuery<WorldKey, NamespacedId> Active { get; }
    IEventSource<Change> Advanced { get; }
}
