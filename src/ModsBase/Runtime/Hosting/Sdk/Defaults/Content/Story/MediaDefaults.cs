using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Content;

internal sealed class MediaDefaults : IAudioCatalog, ILocalization, IShopCat
{
    private static readonly MediaDefaults Instance = new();

    private MediaDefaults() { }

    IContentRegistry<AudioSpec> IAudioCatalog.Cues => Unavailable.Registry<AudioSpec>();
    IContentRegistry<VoiceSpec> IAudioCatalog.Voices => Unavailable.Registry<VoiceSpec>();
    IContentRegistry<TrackSpec> IAudioCatalog.Music => Unavailable.Registry<TrackSpec>();
    ICommand<Playback> IAudioCatalog.Play => Unavailable.Command<Playback>();
    ILeaseBroker<Handle, float> IAudioCatalog.Gain => Unavailable.Leases<float>();

    IContentRegistry<LocalizedText> ILocalization.Strings => Unavailable.Registry<LocalizedText>();
    IQuery<TextRequest, string> ILocalization.Resolve => Unavailable.Query<TextRequest, string>();
    IEventSource<Change> ILocalization.LocaleChanged => Unavailable.Events<Change>();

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
