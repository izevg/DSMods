using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

/// <summary>
/// Registered storefront tab specification projected into PC order, decor, or gacha screens (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StoreTab(
    NamespacedId Store,
    TextRef Label,
    NamespacedId Section,
    int Order
)
{
    public NamespacedId Store { get; } = Store;
    public TextRef Label { get; } = Label;
    public NamespacedId Section { get; } = Section;
    public int Order { get; } = Order;
}

/// <summary>
/// Immutable offer entry evaluated inside <see cref="IStorefront.Filter"/> (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct OfferItem(
    NamespacedId Product,
    NamespacedId Distributor,
    NamespacedId? Pack,
    bool Custom,
    bool Locked,
    TextRef LockReason
)
{
    public NamespacedId Product { get; } = Product;
    public NamespacedId Distributor { get; } = Distributor;
    public NamespacedId? Pack { get; } = Pack;
    public bool Custom { get; } = Custom;
    public bool Locked { get; } = Locked;
    public TextRef LockReason { get; } = LockReason;
}

/// <summary>
/// Immutable storefront offer collection filtered and ordered by <see cref="IStorefront.Filter"/> (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct OfferList(
    NamespacedId Store,
    NamespacedId Section,
    IReadOnlyList<OfferItem> Offers
)
{
    public NamespacedId Store { get; } = Store;
    public NamespacedId Section { get; } = Section;
    public IReadOnlyList<OfferItem> Offers { get; } = SnapshotList.Copy(Offers);
}

/// <summary>
/// Navigation request context passed through <see cref="IStorefront.Navigate"/> (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StoreRoute(
    NamespacedId Store,
    NamespacedId Section,
    NamespacedId? Distributor,
    string SiteAddress
)
{
    public NamespacedId Store { get; } = Store;
    public NamespacedId Section { get; } = Section;
    public NamespacedId? Distributor { get; } = Distributor;
    public string SiteAddress { get; } = SiteAddress ?? string.Empty;
}

/// <summary>
/// Navigation routing decision returned by <see cref="IStorefront.Navigate"/> (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RouteDecision(
    bool Allowed,
    NamespacedId TargetSection,
    string SiteAddress
)
{
    public bool Allowed { get; } = Allowed;
    public NamespacedId TargetSection { get; } = TargetSection;
    public string SiteAddress { get; } = SiteAddress ?? string.Empty;
}

/// <summary>
/// Command payload requesting a single revision-checked refresh of a PC storefront screen (C10).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct StoreRevision(NamespacedId Store, long Revision)
{
    public NamespacedId Store { get; } = Store;
    public long Revision { get; } = Revision;
}

/// <summary>
/// Extends existing PC order, furniture/decor, and gacha storefronts with tabs, offer filters, routing, and refreshes (C10).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces dozens of Harmony hooks on <c>OrderScreen</c>,
/// <c>DepthPcScreen</c>, <c>GachaPcScreen</c>, <c>PcAppBar</c>, <c>PcApps.SiteUrl</c>,
/// <c>OrderModel.GetOffers</c>, and temporary catalogue injection with finalizer cleanup.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.StorefrontAdapter</c>. Maps distributor, author, pack,
/// vanilla/custom, section, selection, lock reason, and browser URL state to immutable snapshots;
/// resolves native tabs and fields once at screen build; exposes typed <see cref="IPanels"/> slots;
/// refreshes once per <see cref="StoreRevision"/>; unwinds transient selection cleanly on veto or
/// exception; and never injects rows into the live catalogue during <c>GetOffers</c>.</para>
/// </remarks>
public interface IStorefront
{
    /// <summary>Registry of custom storefront tabs and sections (C10).</summary>
    IContentRegistry<StoreTab> Tabs { get; }

    /// <summary>Decorates visible storefront offers, filtering, and sort ordering (C10).</summary>
    IDecorators<OfferList, OfferList> Filter { get; }

    /// <summary>Decorates storefront section navigation, distributor selection, and site URLs (C10).</summary>
    IDecorators<StoreRoute, RouteDecision> Navigate { get; }

    /// <summary>Requests a revision-checked storefront UI refresh (C10).</summary>
    ICommand<StoreRevision> Refresh { get; }
}
