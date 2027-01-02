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

public interface IAudioCatalog
{
    IContentRegistry<AudioSpec> Cues { get; }
    IContentRegistry<VoiceSpec> Voices { get; }
    IContentRegistry<TrackSpec> Music { get; }
    ICommand<Playback> Play { get; }
    ILeaseBroker<Handle, float> Gain { get; }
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

public interface ILocalization
{
    IContentRegistry<LocalizedText> Strings { get; }
    IQuery<TextRequest, string> Resolve { get; }
    IEventSource<Change> LocaleChanged { get; }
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

public interface IShopCat
{
    IContentRegistry<CatSpec> Cats { get; }
    IQuery<WorldKey, CatView> Current { get; }
    IEventSource<Change> Action { get; }
    IDecorators<CatView, NamespacedId> Goal { get; }
}
