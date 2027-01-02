using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IAudioCatalog"/> (B20),
/// <see cref="ILocalization"/> (B21), and <see cref="IShopCat"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.AudioAdapter</c> (publicized <c>HsAudio</c> playlist
/// leasing and track skipping), <c>LocalizationAdapter</c> (owner-scoped <c>LocDb.Find</c> fallback
/// resolution), and <c>ShopCatAdapter</c>.
/// </remarks>
internal sealed class MediaDefaults : IAudioCatalog, ILocalization, IShopCat
{
    private static readonly MediaDefaults Instance = new();

    private MediaDefaults() { }

    IContentRegistry<AudioSpec> IAudioCatalog.Cues => Unavailable.Registry<AudioSpec>();
    IContentRegistry<VoiceSpec> IAudioCatalog.Voices => Unavailable.Registry<VoiceSpec>();
    IContentRegistry<TrackSpec> IAudioCatalog.Music => Unavailable.Registry<TrackSpec>();
    ICommand<Playback> IAudioCatalog.Play => Unavailable.Command<Playback>();
    ILeaseBroker<Handle, float> IAudioCatalog.Gain => Unavailable.Leases<float>();
    ILeaseBroker<Handle, PlaylistSpec> IAudioCatalog.Playlist => Unavailable.Leases<PlaylistSpec>();
    IQuery<Handle, TrackState> IAudioCatalog.Playing => Unavailable.Query<Handle, TrackState>();
    ICommand<TrackStep> IAudioCatalog.Skip => Unavailable.Command<TrackStep>();

    IContentRegistry<LocalizedText> ILocalization.Strings => Unavailable.Registry<LocalizedText>();
    IQuery<TextRequest, string> ILocalization.Resolve => Unavailable.Query<TextRequest, string>();
    IEventSource<Change> ILocalization.LocaleChanged => Unavailable.Events<Change>();
    IDecorators<LegacyText, TextResolution> ILocalization.Fallback =>
        Unavailable.Decorators<LegacyText, TextResolution>();

    IContentRegistry<CatSpec> IShopCat.Cats => Unavailable.Registry<CatSpec>();
    IQuery<WorldKey, CatView> IShopCat.Current => Unavailable.Query<WorldKey, CatView>();
    IEventSource<Change> IShopCat.Action => Unavailable.Events<Change>();
    IDecorators<CatView, NamespacedId> IShopCat.Goal =>
        Unavailable.Decorators<CatView, NamespacedId>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IAudioCatalog>("audiocatalog", Instance);
        services.RegisterDefault<ILocalization>("localization", Instance);
        services.RegisterDefault<IShopCat>("shopcat", Instance);
    }
}
