using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

/// <summary>
/// World audio arbitration policy while decoded video plays via <see cref="IMediaPlayback"/> (C03).
/// </summary>
public enum MediaAudioPolicy
{
    /// <summary>Mix decoded media audio alongside ambient shop audio.</summary>
    Mix = 0,

    /// <summary>Duck ambient shop audio while media plays.</summary>
    Duck = 1,

    /// <summary>Pause ambient world audio until playback stops or the lease releases.</summary>
    PauseWorld = 2,
}

/// <summary>
/// Playback transport command dispatched via <see cref="IMediaPlayback.Control"/> (C03).
/// </summary>
public enum MediaAction
{
    /// <summary>Start or resume media playback.</summary>
    Play = 0,

    /// <summary>Pause media playback at the current timestamp.</summary>
    Pause = 1,

    /// <summary>Seek playback to <see cref="MediaControl.Value"/> seconds.</summary>
    Seek = 2,

    /// <summary>Stop playback and reset playhead.</summary>
    Stop = 3,

    /// <summary>Toggle destination display power state.</summary>
    Power = 4,

    /// <summary>Update playback output volume to <see cref="MediaControl.Value"/>.</summary>
    SetVolume = 5,
}

/// <summary>
/// Observable playback lifecycle state emitted by <see cref="IMediaPlayback.State"/> (C03).
/// </summary>
public enum MediaStatus
{
    /// <summary>No media is bound to the destination.</summary>
    Idle = 0,

    /// <summary>Asynchronous decoder preparation is in progress.</summary>
    Preparing = 1,

    /// <summary>Media is actively playing.</summary>
    Playing = 2,

    /// <summary>Media is paused.</summary>
    Paused = 3,

    /// <summary>Media playback stopped cleanly.</summary>
    Stopped = 4,

    /// <summary>Decoder or asset binding encountered an error.</summary>
    Faulted = 5,
}

/// <summary>
/// Lease payload binding a decoded video asset to an inspect UI slot or in-world screen surface (C03).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct MediaRequest(
    Asset Media,
    Handle Destination,
    NamespacedId TargetRole,
    bool Loop,
    int MaxHeight,
    float ResumeSeconds,
    float Volume,
    MediaAudioPolicy AudioPolicy
)
{
    public Asset Media { get; } = Media;
    public Handle Destination { get; } = Destination;
    public NamespacedId TargetRole { get; } = TargetRole;
    public bool Loop { get; } = Loop;
    public int MaxHeight { get; } = MaxHeight;
    public float ResumeSeconds { get; } = ResumeSeconds;
    public float Volume { get; } = Volume;
    public MediaAudioPolicy AudioPolicy { get; } = AudioPolicy;
}

/// <summary>
/// Command payload controlling an active leased media playback session (C03).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct MediaControl(Handle Destination, MediaAction Action, float Value)
{
    public Handle Destination { get; } = Destination;
    public MediaAction Action { get; } = Action;
    public float Value { get; } = Value;
}

/// <summary>
/// Immutable playback state update emitted by <see cref="IMediaPlayback.State"/> (C03).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct MediaState(
    Handle Destination,
    MediaStatus Status,
    float PositionSeconds,
    float DurationSeconds,
    PortStatus Error
)
{
    public Handle Destination { get; } = Destination;
    public MediaStatus Status { get; } = Status;
    public float PositionSeconds { get; } = PositionSeconds;
    public float DurationSeconds { get; } = DurationSeconds;
    public PortStatus Error { get; } = Error;
}

/// <summary>
/// Leases decoded video/audio playback onto inspect UI widgets or in-world display surfaces (C03).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces direct <c>UnityEngine.Video.VideoPlayer</c>, manual
/// <c>RenderTexture</c> lifecycle management, global <c>AudioListener.pause</c> toggling, and
/// UI/world surface video wiring (e.g., DVD inspect playback and in-world shop TVs).</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.MediaAdapter</c>. Creates a scoped <c>VideoPlayer</c>,
/// <c>RenderTexture</c>, and audio output per leased destination targeting either a
/// <see cref="IPanels"/> UI slot or an <see cref="Engine.ISurfaceStyles"/> world screen; enforces
/// scoped audio duck/pause without leaking global <c>AudioListener.pause</c>; validates destination
/// generation on asynchronous prepare callbacks; surfaces decode errors via <see cref="State"/>;
/// and detaches callbacks and releases render textures atomically on close or lease release.</para>
/// </remarks>
public interface IMediaPlayback
{
    /// <summary>Leases decoded media playback onto a UI or world screen destination handle (C03).</summary>
    ILeaseBroker<Handle, MediaRequest> Playback { get; }

    /// <summary>Submits play, pause, seek, power, volume, or stop commands to a destination (C03).</summary>
    ICommand<MediaControl> Control { get; }

    /// <summary>Emitted when playback status, playhead checkpoints, or errors transition (C03).</summary>
    IEventSource<MediaState> State { get; }
}
