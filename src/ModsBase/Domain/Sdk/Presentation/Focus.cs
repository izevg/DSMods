using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

/// <summary>
/// Arbitration exclusivity mode for a leased <see cref="IInputFocus"/> capture (C05).
/// </summary>
public enum FocusMode
{
    /// <summary>Observe and selectively consume actions while passing unhandled input through.</summary>
    Transparent = 0,

    /// <summary>Capture keyboard, cursor, and pad focus exclusively until the lease releases.</summary>
    Exclusive = 1,
}

/// <summary>
/// Lease payload claiming scoped keyboard, cursor, gameplay-hold, and pad focus arbitration (C05).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct FocusRequest(
    NamespacedId Context,
    FocusMode Mode,
    bool HoldGameplay,
    bool ShowCursor,
    bool CapturePad
)
{
    public NamespacedId Context { get; } = Context;
    public FocusMode Mode { get; } = Mode;
    public bool HoldGameplay { get; } = HoldGameplay;
    public bool ShowCursor { get; } = ShowCursor;
    public bool CapturePad { get; } = CapturePad;
}

/// <summary>
/// Immutable input action context routed through <see cref="IInputFocus.Dispatch"/> (C05).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct InputAction(
    Handle Owner,
    NamespacedId Context,
    NamespacedId ActionId,
    int Frame,
    bool Repeat
)
{
    public Handle Owner { get; } = Owner;
    public NamespacedId Context { get; } = Context;
    public NamespacedId ActionId { get; } = ActionId;
    public int Frame { get; } = Frame;
    public bool Repeat { get; } = Repeat;
}

/// <summary>
/// Arbitrates scoped keyboard, cursor, gameplay modal hold, inspect, remote, and gamepad focus (C05).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces manual <c>ShopGame.ModalHolds</c> mutations, cursor
/// lock/visibility toggling, and conflicting Harmony prefixes on <c>InspectScreen.Tick</c>,
/// <c>InspectScreen.OnPad</c>, <c>InspectScreen.HandleBack</c>, and <c>HsPadNav</c>.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.InputAdapter</c>. Grants one scoped owner per
/// device/context in <see cref="FocusMode.Transparent"/> or <see cref="FocusMode.Exclusive"/> mode,
/// integrates <c>ShopGame.ModalHolds</c>, cursor state, and <c>HsPadNav</c> through one gateway,
/// consumes only actions approved by <see cref="Dispatch"/>, and restores previous focus atomically
/// on hide, stale UI root, exception, or lease release.</para>
/// </remarks>
public interface IInputFocus
{
    /// <summary>Leases scoped input focus, cursor visibility, and gameplay modal hold (C05).</summary>
    ILeaseBroker<Handle, FocusRequest> Capture { get; }

    /// <summary>Decorates typed input action consumption and handoff across active focus owners (C05).</summary>
    IDecorators<InputAction, InputDecision> Dispatch { get; }
}
