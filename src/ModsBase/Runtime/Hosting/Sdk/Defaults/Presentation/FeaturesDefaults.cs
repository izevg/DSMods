using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Presentation;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Presentation;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IMediaPlayback"/> (C03),
/// <see cref="IShelfSigns"/> (C04), <see cref="IInputFocus"/> (C05),
/// <see cref="IItemEditor"/> (C08), and <see cref="IStorefront"/> (C10).
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.MediaAdapter</c> (scoped <c>VideoPlayer</c>,
/// <c>RenderTexture</c>, and audio duck/pause leases), <c>SignAdapter</c> (indexed shelf anchors,
/// font handles, and preview/commit persistence), <c>InputAdapter</c> (<c>ShopGame.ModalHolds</c>,
/// cursor, and <c>HsPadNav</c> arbitration), <c>EditorAdapter</c> (provider-based maker tabs and
/// staged attachment transactions), and <c>StorefrontAdapter</c> (PC store tabs, offer filters, and
/// navigation without transient catalog injection).
/// </remarks>
internal sealed class FeaturesDefaults
    : IMediaPlayback,
        IShelfSigns,
        IInputFocus,
        IItemEditor,
        IStorefront
{
    private static readonly FeaturesDefaults Instance = new();

    private FeaturesDefaults() { }

    ILeaseBroker<Handle, MediaRequest> IMediaPlayback.Playback =>
        Unavailable.Leases<MediaRequest>();
    ICommand<MediaControl> IMediaPlayback.Control => Unavailable.Command<MediaControl>();
    IEventSource<MediaState> IMediaPlayback.State => Unavailable.Events<MediaState>();

    IContentRegistry<SignTemplate> IShelfSigns.Templates => Unavailable.Registry<SignTemplate>();
    ILeaseBroker<SignAnchor, SignDesign> IShelfSigns.Preview =>
        Unavailable.Leases<SignAnchor, SignDesign>();
    ICommand<SignEdit> IShelfSigns.Commit => Unavailable.Command<SignEdit>();

    ILeaseBroker<Handle, FocusRequest> IInputFocus.Capture => Unavailable.Leases<FocusRequest>();
    IDecorators<InputAction, InputDecision> IInputFocus.Dispatch =>
        Unavailable.Decorators<InputAction, InputDecision>();

    IContentRegistry<EditorPanel> IItemEditor.Panels => Unavailable.Registry<EditorPanel>();
    IEventSource<EditStage> IItemEditor.Stages => Unavailable.Events<EditStage>();
    ICommand<AttachmentEdit> IItemEditor.Stage => Unavailable.Command<AttachmentEdit>();
    IQuery<NamespacedId, ItemAssets> IItemEditor.Assets =>
        Unavailable.Query<NamespacedId, ItemAssets>();

    IContentRegistry<StoreTab> IStorefront.Tabs => Unavailable.Registry<StoreTab>();
    IDecorators<OfferList, OfferList> IStorefront.Filter =>
        Unavailable.Decorators<OfferList, OfferList>();
    IDecorators<StoreRoute, RouteDecision> IStorefront.Navigate =>
        Unavailable.Decorators<StoreRoute, RouteDecision>();
    ICommand<StoreRevision> IStorefront.Refresh => Unavailable.Command<StoreRevision>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IMediaPlayback>("mediaplayback", Instance);
        services.RegisterDefault<IShelfSigns>("shelfsigns", Instance);
        services.RegisterDefault<IInputFocus>("inputfocus", Instance);
        services.RegisterDefault<IItemEditor>("itemeditor", Instance);
        services.RegisterDefault<IStorefront>("storefront", Instance);
    }
}
