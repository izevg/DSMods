using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Extras;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Empty;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Defaults.Extras;

/// <summary>
/// Default fail-closed no-op provider for <see cref="IGachaCatalog"/> (B13),
/// <see cref="IGachaPlay"/>, and <see cref="IGachaPanel"/>.
/// </summary>
/// <remarks>
/// v0.2.0 Implementation Contract: Replaced by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GachaAdapter</c> (joining series styles, toy construction
/// overrides preserving native pooling, and missing-series capsule reconciliation),
/// <c>GachaPlayAdapter</c>, and <c>GachaPanelAdapter</c>.
/// </remarks>
internal sealed class GachaDefaults : IGachaCatalog, IGachaPlay, IGachaPanel
{
    private static readonly GachaDefaults Instance = new();

    private GachaDefaults() { }

    IContentRegistry<SeriesSpec> IGachaCatalog.Series => Unavailable.Registry<SeriesSpec>();
    IContentRegistry<PrizeSpec> IGachaCatalog.Items => Unavailable.Registry<PrizeSpec>();
    IContentRegistry<MachineSpec> IGachaCatalog.Machines => Unavailable.Registry<MachineSpec>();
    IContentRegistry<PrizeStyle> IGachaCatalog.Styles => Unavailable.Registry<PrizeStyle>();
    IDecorators<ToyRequest, ToyPlan> IGachaCatalog.Build =>
        Unavailable.Decorators<ToyRequest, ToyPlan>();
    IDecorators<MachineLoad, CapsuleState> IGachaCatalog.Restore =>
        Unavailable.Decorators<MachineLoad, CapsuleState>();

    IQuery<Handle, int> IGachaPlay.Stock => Unavailable.Query<Handle, int>();
    IDecorators<RollInput, IReadOnlyList<Weight>> IGachaPlay.Drops =>
        Unavailable.Decorators<RollInput, IReadOnlyList<Weight>>();
    IEventSource<Intent> IGachaPlay.Rolling => Unavailable.Events<Intent>();
    IEventSource<Change> IGachaPlay.Revealed => Unavailable.Events<Change>();

    IQuery<WorldKey, IReadOnlyList<NamespacedId>> IGachaPanel.Offers =>
        Unavailable.Query<WorldKey, IReadOnlyList<NamespacedId>>();
    IEventSource<Change> IGachaPanel.Screen => Unavailable.Events<Change>();

    internal static void Register(ServiceRegistry services)
    {
        services.RegisterDefault<IGachaCatalog>("gachacatalog", Instance);
        services.RegisterDefault<IGachaPlay>("gachaplay", Instance);
        services.RegisterDefault<IGachaPanel>("gachapanel", Instance);
    }
}
