using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IKeyBindings"/>, <see cref="IGamepad"/>,
/// and <see cref="ISettings"/> (B23).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.KeyBindingsAdapter</c>, <c>GamepadAdapter</c>, and
/// <c>SettingsAdapter</c> (binding typed BepInEx entries once, migrating legacy aliases, caching
/// typed values, and signaling restart-only changes via <see cref="ISettings.Changed"/>).
/// </remarks>
internal sealed class InputDefaults : IKeyBindings, IGamepad, ISettings
{
    private static readonly InputDefaults Instance = new();

    private InputDefaults() { }

    IContentRegistry<BindingSpec> IKeyBindings.Commands => Unavailable.Registry<BindingSpec>();
    IQuery<NamespacedId, bool> IKeyBindings.Held => Unavailable.Query<NamespacedId, bool>();
    IEventSource<Change> IKeyBindings.Pressed => Unavailable.Events<Change>();
    IEventSource<Intent> IKeyBindings.Rebinding => Unavailable.Events<Intent>();

    IQuery<WorldKey, Handle> IGamepad.Focus => Unavailable.Query<WorldKey, Handle>();
    IDecorators<NavInput, Handle> IGamepad.Navigate => Unavailable.Decorators<NavInput, Handle>();
    ILeaseBroker<Handle, NamespacedId> IGamepad.Capture => Unavailable.Leases<NamespacedId>();

    IContentRegistry<OptionSpec> ISettings.Options => Unavailable.Registry<OptionSpec>();
    ICommand<OptionValue> ISettings.Set => Unavailable.Command<OptionValue>();
    IEventSource<Change> ISettings.Applied => Unavailable.Events<Change>();
    IEventSource<SettingChange> ISettings.Changed => Unavailable.Events<SettingChange>();

    PortResult<T> ISettings.Read<T>(SettingKey<T> key) =>
        new(PortStatus.Unavailable, key.DefaultValue);

    PortStatus ISettings.Write<T>(SettingKey<T> key, T value) => PortStatus.Unavailable;

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IKeyBindings>("keybindings", Instance);
        services.RegisterDefault<IGamepad>("gamepad", Instance);
        services.RegisterDefault<ISettings>("settings", Instance);
    }
}
