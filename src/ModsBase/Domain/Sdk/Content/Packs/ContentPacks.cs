using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Content;

/// <summary>
/// Registered pack schema defining an approved pack subdirectory, format identifier, and allowed file extensions (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PackSchema(
    NamespacedId Format,
    string RootSubdir,
    IReadOnlyList<string> Extensions
)
{
    public NamespacedId Format { get; } = Format;
    public string RootSubdir { get; } = RootSubdir ?? string.Empty;
    public IReadOnlyList<string> Extensions { get; } = SnapshotList.Copy(Extensions);
}

/// <summary>
/// Query filter selecting discovered content pack assets by schema, owner mod, and validity (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PackFilter(
    NamespacedId? Schema,
    string OwnerModId,
    bool IncludeInvalid
)
{
    public NamespacedId? Schema { get; } = Schema;
    public string OwnerModId { get; } = OwnerModId ?? string.Empty;
    public bool IncludeInvalid { get; } = IncludeInvalid;
}

/// <summary>
/// Immutable metadata for one discovered asset inside a content pack root (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PackAssetEntry(
    NamespacedId AssetId,
    string RelativePath,
    string Digest,
    long Length,
    bool Valid
)
{
    public NamespacedId AssetId { get; } = AssetId;
    public string RelativePath { get; } = RelativePath ?? string.Empty;
    public string Digest { get; } = Digest ?? string.Empty;
    public long Length { get; } = Length;
    public bool Valid { get; } = Valid;
}

/// <summary>
/// Revisioned discovery snapshot returned by <see cref="IContentPacks.Discover"/> (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PackView(long Revision, IReadOnlyList<PackAssetEntry> Assets)
{
    public long Revision { get; } = Revision;
    public IReadOnlyList<PackAssetEntry> Assets { get; } = SnapshotList.Copy(Assets);
}

/// <summary>
/// Command payload importing a validated batch of pack assets into host-managed asset handles (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ImportBatch(
    NamespacedId Schema,
    IReadOnlyList<NamespacedId> AssetIds,
    bool ReplaceExisting
)
{
    public NamespacedId Schema { get; } = Schema;
    public IReadOnlyList<NamespacedId> AssetIds { get; } = SnapshotList.Copy(AssetIds);
    public bool ReplaceExisting { get; } = ReplaceExisting;
}

/// <summary>
/// Command payload rendering an off-screen product thumbnail or studio preview into a scoped asset (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PreviewRecipe(
    NamespacedId Product,
    Vector4 UvCrop,
    Vector3 CameraOffset,
    Vector4 BackgroundColor,
    int OutputWidth,
    int OutputHeight
)
{
    public NamespacedId Product { get; } = Product;
    public Vector4 UvCrop { get; } = UvCrop;
    public Vector3 CameraOffset { get; } = CameraOffset;
    public Vector4 BackgroundColor { get; } = BackgroundColor;
    public int OutputWidth { get; } = OutputWidth;
    public int OutputHeight { get; } = OutputHeight;
}

/// <summary>
/// Immutable notification emitted when content pack discovery or import revisions change (C07).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PackDelta(
    NamespacedId Schema,
    long Revision,
    int ImportedCount,
    int RetiredCount
)
{
    public NamespacedId Schema { get; } = Schema;
    public long Revision { get; } = Revision;
    public int ImportedCount { get; } = ImportedCount;
    public int RetiredCount { get; } = RetiredCount;
}

/// <summary>
/// Discovers, validates, decodes, and imports external content packs and renders off-screen asset previews (C07).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc filesystem scanners, reflection-based JSON walkers,
/// custom OBJ/GLB/VRM/STL/MP3/OGG/WAV/PNG loaders, loose shelf sign folders, and temporary studio
/// camera rigs for thumbnail generation.</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.PackAdapter</c>. Indexes approved provider roots and
/// relative asset IDs; decodes <c>item.json</c>, <c>series.json</c>, <c>dress.txt</c>, pieces, and
/// loose sign folders via generated codecs and host media readers (disabling only missing optional
/// decoders fail-closed); verifies schemas, dimensions, digests, ownership, and duplicate IDs;
/// renders <see cref="RenderPreview"/> off-screen into scoped assets; retains prior revisions until
/// active consumers release them; and never exposes raw filesystem paths across mod boundaries.</para>
/// </remarks>
public interface IContentPacks
{
    /// <summary>Registry of approved content pack schemas (C07).</summary>
    IContentRegistry<PackSchema> Schemas { get; }

    /// <summary>Queries discovered content pack entries matching a filter (C07).</summary>
    IQuery<PackFilter, PackView> Discover { get; }

    /// <summary>Imports a batch of discovered pack entries into validated host asset handles (C07).</summary>
    ICommand<ImportBatch> Import { get; }

    /// <summary>Queues an off-screen studio preview render for a product recipe (C07).</summary>
    ICommand<PreviewRecipe> RenderPreview { get; }

    /// <summary>Emitted when pack assets are imported, refreshed, or retired (C07).</summary>
    IEventSource<PackDelta> Changed { get; }
}
