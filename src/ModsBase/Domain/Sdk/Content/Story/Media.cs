using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

[StructLayout(LayoutKind.Auto)]
public readonly record struct AudioSpec(Asset Clip, NamespacedId Bus, float Gain)
{
    public Asset Clip { get; } = Clip;
    public NamespacedId Bus { get; } = Bus;
    public float Gain { get; } = Gain;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct VoiceSpec(NamespacedId Speaker, NamespacedId Cue, NamespacedId Locale)
{
    public NamespacedId Speaker { get; } = Speaker;
    public NamespacedId Cue { get; } = Cue;
    public NamespacedId Locale { get; } = Locale;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TrackSpec(NamespacedId Cue, bool Loop)
{
    public NamespacedId Cue { get; } = Cue;
    public bool Loop { get; } = Loop;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Playback(NamespacedId Cue, Handle Source, Vector3 Position)
{
    public NamespacedId Cue { get; } = Cue;
    public Handle Source { get; } = Source;
    public Vector3 Position { get; } = Position;
}

/// <summary>
/// Lease payload defining a scoped shop music playlist override for an audio bus (B20).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PlaylistSpec(
    NamespacedId Bus,
    IReadOnlyList<NamespacedId> Tracks,
    bool Loop,
    float Volume
)
{
    public NamespacedId Bus { get; } = Bus;
    public IReadOnlyList<NamespacedId> Tracks { get; } = SnapshotList.Copy(Tracks);
    public bool Loop { get; } = Loop;
    public float Volume { get; } = Volume;
}

/// <summary>
/// Immutable snapshot of the currently playing track on a leased or native audio bus (B20).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TrackState(
    NamespacedId Bus,
    NamespacedId CurrentTrack,
    int TrackIndex,
    float PositionSeconds,
    bool Playing
)
{
    public NamespacedId Bus { get; } = Bus;
    public NamespacedId CurrentTrack { get; } = CurrentTrack;
    public int TrackIndex { get; } = TrackIndex;
    public float PositionSeconds { get; } = PositionSeconds;
    public bool Playing { get; } = Playing;
}

/// <summary>
/// Command payload requesting a relative track step on an audio bus (B20).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TrackStep(Handle Bus, int Offset)
{
    public Handle Bus { get; } = Bus;
    public int Offset { get; } = Offset;
}

/// <summary>
/// Registers audio cues, voice lines, and music tracks, and controls playback, gain, and shop playlists.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces private reflection into <c>HsAudio._player</c>,
/// <c>_music</c>, <c>_musicIdx</c>, and mixer sources for custom shop playlists, next-track controls,
/// and local MP3/OGG/WAV music playback.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.AudioAdapter</c>. Binds <c>HsAudio</c> bank and player
/// indices at startup via publicized types, indexes clip identity on track transitions, swaps only
/// the target bus playlist while preserving offsets/loop/volume, and restores prior playlist state
/// atomically when a <see cref="Playlist"/> lease releases. Zero hot-path reflection.</para>
/// </remarks>
public interface IAudioCatalog
{
    /// <summary>Registry of sound effect cues.</summary>
    IContentRegistry<AudioSpec> Cues { get; }

    /// <summary>Registry of localized voice cue bindings.</summary>
    IContentRegistry<VoiceSpec> Voices { get; }

    /// <summary>Registry of music track definitions.</summary>
    IContentRegistry<TrackSpec> Music { get; }

    /// <summary>Submits a one-shot or positioned audio playback request.</summary>
    ICommand<Playback> Play { get; }

    /// <summary>Leases a reversible gain multiplier on a target audio handle.</summary>
    ILeaseBroker<Handle, float> Gain { get; }

    /// <summary>Leases a reversible playlist override for a shop audio bus (B20).</summary>
    ILeaseBroker<Handle, PlaylistSpec> Playlist { get; }

    /// <summary>Queries the active track state for an audio bus handle (B20).</summary>
    IQuery<Handle, TrackState> Playing { get; }

    /// <summary>Advances or rewinds the active playlist on a bus by a relative step (B20).</summary>
    ICommand<TrackStep> Skip { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct LocalizedText(NamespacedId Locale, string Value)
{
    public NamespacedId Locale { get; } = Locale;
    public string Value { get; } = Value ?? string.Empty;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TextRequest(NamespacedId Locale, TextRef Text)
{
    public NamespacedId Locale { get; } = Locale;
    public TextRef Text { get; } = Text;
}

/// <summary>
/// Legacy raw bilingual text pair passed through <see cref="ILocalization.Fallback"/> (B21).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct LegacyText(NamespacedId Locale, string Primary, string Secondary)
{
    public NamespacedId Locale { get; } = Locale;
    public string Primary { get; } = Primary ?? string.Empty;
    public string Secondary { get; } = Secondary ?? string.Empty;
}

/// <summary>
/// Resolution result returned by <see cref="ILocalization.Fallback"/> decorators (B21).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TextResolution(bool Matched, string Value, NamespacedId? ResolvedKey)
{
    public bool Matched { get; } = Matched;
    public string Value { get; } = Value ?? string.Empty;
    public NamespacedId? ResolvedKey { get; } = ResolvedKey;
}

/// <summary>
/// Registers localized strings, resolves text keys, and intercepts legacy lookup fallbacks.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>LocDb.Find</c> and ad-hoc language
/// switches for bilingual titles, labels, and mod-authored items.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.LocalizationAdapter</c>. Maps source text pairs and
/// locales to owned keys during import, precomputes reverse aliases, respects explicit localized
/// values, replaces only owner-matched entries in <see cref="Fallback"/>, and invalidates caches on
/// <see cref="LocaleChanged"/>.</para>
/// </remarks>
public interface ILocalization
{
    /// <summary>Registry of localized text entries keyed by namespaced ID.</summary>
    IContentRegistry<LocalizedText> Strings { get; }

    /// <summary>Resolves a <see cref="TextRef"/> for a target locale.</summary>
    IQuery<TextRequest, string> Resolve { get; }

    /// <summary>Emitted when the active game locale changes.</summary>
    IEventSource<Change> LocaleChanged { get; }

    /// <summary>Decorates legacy raw-text fallback lookup resolution (B21).</summary>
    IDecorators<LegacyText, TextResolution> Fallback { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CatSpec(Asset Model, NamespacedId AnimationSet, NamespacedId Voice)
{
    public Asset Model { get; } = Model;
    public NamespacedId AnimationSet { get; } = AnimationSet;
    public NamespacedId Voice { get; } = Voice;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CatView(Handle Cat, Pose Pose, NamespacedId Activity)
{
    public Handle Cat { get; } = Cat;
    public Pose Pose { get; } = Pose;
    public NamespacedId Activity { get; } = Activity;
}

/// <summary>
/// Registers shop cat variants, queries live cat state, and decorates shop cat goal selection.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Enables custom shop cat models, animations, and idle behavior
/// without patching native cat controllers.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.ShopCatAdapter</c>. Binds the indexed shop cat actor on
/// world attach, projects immutable <see cref="CatView"/> snapshots, and validates goal decisions
/// against registered activities.</para>
/// </remarks>
public interface IShopCat
{
    /// <summary>Registry of shop cat specifications.</summary>
    IContentRegistry<CatSpec> Cats { get; }

    /// <summary>Queries the current shop cat handle, pose, and activity.</summary>
    IQuery<WorldKey, CatView> Current { get; }

    /// <summary>Emitted when the shop cat transitions activity.</summary>
    IEventSource<Change> Action { get; }

    /// <summary>Decorates the next activity goal chosen by the shop cat.</summary>
    IDecorators<CatView, NamespacedId> Goal { get; }
}
