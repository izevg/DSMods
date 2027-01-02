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

/// <summary>
/// Registers scoped keyboard/button bindings, queries held state, and emits press and rebinding events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>Input.GetKeyDown</c> polling and custom key
/// config strings across mods that bind stash, editor, remote, or shelf hotkeys.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.KeyBindingsAdapter</c>. Coordinates scoped command
/// arbitration with <see cref="IInputFocus"/>, respects active modal holds, and releases owner
/// bindings atomically on plugin teardown.</para>
/// </remarks>
public interface IKeyBindings
{
    /// <summary>Registry of scoped input command bindings.</summary>
    IContentRegistry<BindingSpec> Commands { get; }

    /// <summary>Queries whether a registered command binding is currently held.</summary>
    IQuery<NamespacedId, bool> Held { get; }

    /// <summary>Emitted when a registered command binding is pressed.</summary>
    IEventSource<Change> Pressed { get; }

    /// <summary>Cancellable event emitted before a binding is reassigned.</summary>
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

/// <summary>
/// Queries gamepad UI focus, decorates directional navigation, and leases pad focus capture.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces direct Harmony patches on <c>HsPadNav.Update</c> and
/// <c>InspectScreen.OnPad</c> for controller-friendly custom screens and overlays.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GamepadAdapter</c>. Integrates with <c>HsPadNav</c> and
/// <see cref="IInputFocus"/> using generation-checked target handles and restores prior focus on
/// lease disposal or UI root teardown.</para>
/// </remarks>
public interface IGamepad
{
    /// <summary>Queries the currently focused UI element handle.</summary>
    IQuery<WorldKey, Handle> Focus { get; }

    /// <summary>Decorates directional focus target selection.</summary>
    IDecorators<NavInput, Handle> Navigate { get; }

    /// <summary>Leases scoped gamepad navigation capture for an owner handle.</summary>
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

/// <summary>
/// Strongly typed setting key describing scope, default value, legacy migration alias, and restart semantics (B23).
/// </summary>
/// <typeparam name="T">The immutable setting value type.</typeparam>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SettingKey<T>(
    NamespacedId Id,
    NamespacedId Scope,
    T DefaultValue,
    string LegacyAlias,
    bool RestartOnly
)
{
    public NamespacedId Id { get; } = Id;
    public NamespacedId Scope { get; } = Scope;
    public T DefaultValue { get; } = DefaultValue;
    public string LegacyAlias { get; } = LegacyAlias ?? string.Empty;
    public bool RestartOnly { get; } = RestartOnly;
}

/// <summary>
/// Immutable notification emitted when a typed mod or host setting changes value (B23).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SettingChange(
    NamespacedId Key,
    NamespacedId Scope,
    long Revision,
    bool RestartRequired
)
{
    public NamespacedId Key { get; } = Key;
    public NamespacedId Scope { get; } = Scope;
    public long Revision { get; } = Revision;
    public bool RestartRequired { get; } = RestartRequired;
}

/// <summary>
/// Registers settings UI options and provides typed global configuration reads, writes, migration, and change events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>ConfigFile.OrphanedEntries</c> reflection,
/// raw BepInEx entry binding boilerplate, and inconsistent global/restart-only toggle handling.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SettingsAdapter</c>. Registers typed keys with explicit
/// scope, default, range, codec, and legacy alias; binds BepInEx config entries once at startup;
/// migrates known legacy keys into cached typed values; keeps per-slot data in
/// <see cref="World.IModSaveStore"/>; and flags restart-only mutations in <see cref="Changed"/>.</para>
/// </remarks>
public interface ISettings
{
    /// <summary>Registry of user-visible settings option definitions.</summary>
    IContentRegistry<OptionSpec> Options { get; }

    /// <summary>Submits a discrete option selection.</summary>
    ICommand<OptionValue> Set { get; }

    /// <summary>Emitted when settings screen changes are applied.</summary>
    IEventSource<Change> Applied { get; }

    /// <summary>Reads a strongly typed setting value by key (B23).</summary>
    PortResult<T> Read<T>(SettingKey<T> key);

    /// <summary>Writes a strongly typed setting value by key (B23).</summary>
    PortStatus Write<T>(SettingKey<T> key, T value);

    /// <summary>Emitted when any typed setting value changes (B23).</summary>
    IEventSource<SettingChange> Changed { get; }
}
