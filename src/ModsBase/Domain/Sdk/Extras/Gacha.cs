using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Extras;

[StructLayout(LayoutKind.Auto)]
public readonly record struct SeriesSpec(TextRef Title, IReadOnlyList<Weight> Prizes)
{
    public TextRef Title { get; } = Title;
    public IReadOnlyList<Weight> Prizes { get; } = SnapshotList.Copy(Prizes);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PrizeSpec(TextRef Name, Asset Model, NamespacedId Rarity)
{
    public TextRef Name { get; } = Name;
    public Asset Model { get; } = Model;
    public NamespacedId Rarity { get; } = Rarity;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct MachineSpec(NamespacedId Series, int CostYen, int Capacity)
{
    public NamespacedId Series { get; } = Series;
    public int CostYen { get; } = CostYen;
    public int Capacity { get; } = Capacity;
}

/// <summary>
/// Presentation styling for a gacha series including localized kind label, header/cover art, and cutout scale (B13).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PrizeStyle(
    NamespacedId Series,
    TextRef KindLabel,
    Asset Header,
    Asset Cover,
    float CutoutScale
)
{
    public NamespacedId Series { get; } = Series;
    public TextRef KindLabel { get; } = KindLabel;
    public Asset Header { get; } = Header;
    public Asset Cover { get; } = Cover;
    public float CutoutScale { get; } = CutoutScale;
}

/// <summary>
/// Context passed to <see cref="IGachaCatalog.Build"/> when constructing a capsule toy instance (B13).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ToyRequest(
    NamespacedId Series,
    NamespacedId Prize,
    Handle Parent,
    bool Pooled
)
{
    public NamespacedId Series { get; } = Series;
    public NamespacedId Prize { get; } = Prize;
    public Handle Parent { get; } = Parent;
    public bool Pooled { get; } = Pooled;
}

/// <summary>
/// Decorated toy construction plan returned by <see cref="IGachaCatalog.Build"/> (B13).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ToyPlan(
    bool Replace,
    Asset? Model,
    Asset? Art,
    float Scale,
    TextRef KindLabel
)
{
    public bool Replace { get; } = Replace;
    public Asset? Model { get; } = Model;
    public Asset? Art { get; } = Art;
    public float Scale { get; } = Scale;
    public TextRef KindLabel { get; } = KindLabel;
}

/// <summary>
/// Context passed to <see cref="IGachaCatalog.Restore"/> when loading saved gacha machine capsules (B13).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct MachineLoad(
    Handle Machine,
    NamespacedId Series,
    int SavedCount,
    bool ProviderPresent
)
{
    public Handle Machine { get; } = Machine;
    public NamespacedId Series { get; } = Series;
    public int SavedCount { get; } = SavedCount;
    public bool ProviderPresent { get; } = ProviderPresent;
}

/// <summary>
/// Reconciled capsule count and missing-series cleanup decision returned by <see cref="IGachaCatalog.Restore"/> (B13).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CapsuleState(int ValidatedCount, bool ClearMissing)
{
    public int ValidatedCount { get; } = ValidatedCount;
    public bool ClearMissing { get; } = ClearMissing;
}

/// <summary>
/// Registers gacha series, prizes, machines, and presentation styles, and decorates toy building and load restoration.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces Harmony patches on <c>GachaCatalog.Parse</c>,
/// <c>GachaConfig.Load</c>, <c>GachaSeriesDef.KindName</c>, <c>GachaToys.Build</c>,
/// <c>CutoutMesh.FromArt</c>, and <c>GachaShop.Load</c> for custom prize series, figures, and
/// graceful missing-series reconciliation.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GachaAdapter</c>. Joins series IDs with art, localized
/// kind labels, prefab recipes, cutout scales, weighted prizes, and parent handles. Installs single
/// gateways on <c>Parse</c> and <c>Load</c>, applies <see cref="Build"/> overrides only for matching
/// IDs while preserving native pooling, and reconciles saved capsule counts via <see cref="Restore"/>
/// when a provider is absent.</para>
/// </remarks>
public interface IGachaCatalog
{
    /// <summary>Registry of gacha prize series definitions.</summary>
    IContentRegistry<SeriesSpec> Series { get; }

    /// <summary>Registry of individual gacha prize definitions.</summary>
    IContentRegistry<PrizeSpec> Items { get; }

    /// <summary>Registry of gacha machine definitions.</summary>
    IContentRegistry<MachineSpec> Machines { get; }

    /// <summary>Registry of series header/cover art, localized kind labels, and cutout scale overrides (B13).</summary>
    IContentRegistry<PrizeStyle> Styles { get; }

    /// <summary>Decorates capsule toy instantiation and custom figure substitution (B13).</summary>
    IDecorators<ToyRequest, ToyPlan> Build { get; }

    /// <summary>Decorates saved machine capsule reconciliation when loading worlds (B13).</summary>
    IDecorators<MachineLoad, CapsuleState> Restore { get; }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct RollInput(Handle Machine, NamespacedId Series, int Remaining)
{
    public Handle Machine { get; } = Machine;
    public NamespacedId Series { get; } = Series;
    public int Remaining { get; } = Remaining;
}

/// <summary>
/// Queries live gacha machine capsule stock, decorates drop weights, and emits roll lifecycle events.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Modifies drop odds or reacts to capsule rolls without patching
/// internal machine state machines.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GachaPlayAdapter</c>. Validates machine handle generation
/// on queries and brackets rolls with cancellable <see cref="Rolling"/> intents.</para>
/// </remarks>
public interface IGachaPlay
{
    /// <summary>Queries remaining capsules in a gacha machine handle.</summary>
    IQuery<Handle, int> Stock { get; }

    /// <summary>Decorates prize drop weights for a capsule roll.</summary>
    IDecorators<RollInput, IReadOnlyList<Weight>> Drops { get; }

    /// <summary>Cancellable event emitted before a capsule roll executes.</summary>
    IEventSource<Intent> Rolling { get; }

    /// <summary>Emitted after a rolled prize is revealed.</summary>
    IEventSource<Change> Revealed { get; }
}

/// <summary>
/// Queries gacha PC store offers and observes gacha panel screen transitions.
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Coordinates custom capsule offer visibility alongside
/// <see cref="Presentation.IStorefront"/> without scraping <c>GachaPcScreen</c> directly.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.GachaPanelAdapter</c>. Projects revisioned offer IDs from
/// the native <c>GachaPcModel</c> without injecting transient rows into live catalogs.</para>
/// </remarks>
public interface IGachaPanel
{
    /// <summary>Queries gacha series IDs offered in the PC storefront.</summary>
    IQuery<WorldKey, IReadOnlyList<NamespacedId>> Offers { get; }

    /// <summary>Emitted when the gacha PC screen opens, refreshes, or closes.</summary>
    IEventSource<Change> Screen { get; }
}
