using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;

namespace DojinshiShop.ModsBase.Domain.Sdk.Presentation;

/// <summary>
/// Lease and commit key identifying a physical shelf fixture, side, and rail sign anchor (C04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SignAnchor(Handle Fixture, int Side, int Rail)
{
    public Handle Fixture { get; } = Fixture;
    public int Side { get; } = Side;
    public int Rail { get; } = Rail;
}

/// <summary>
/// Registered shelf header background card template with native dimensions and baked-title flag (C04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SignTemplate(
    Asset Background,
    int WidthPixels,
    int HeightPixels,
    bool HasBakedTitle
)
{
    public Asset Background { get; } = Background;
    public int WidthPixels { get; } = WidthPixels;
    public int HeightPixels { get; } = HeightPixels;
    public bool HasBakedTitle { get; } = HasBakedTitle;
}

/// <summary>
/// Immutable shelf sign composition describing template, font, editable title, colors, and border (C04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SignDesign(
    NamespacedId? Template,
    Asset? Font,
    string Title,
    Vector4 TextColor,
    Vector4 BorderColor,
    float FontSize,
    bool ShowBorder
)
{
    public NamespacedId? Template { get; } = Template;
    public Asset? Font { get; } = Font;
    public string Title { get; } = Title ?? string.Empty;
    public Vector4 TextColor { get; } = TextColor;
    public Vector4 BorderColor { get; } = BorderColor;
    public float FontSize { get; } = FontSize;
    public bool ShowBorder { get; } = ShowBorder;
}

/// <summary>
/// Command payload committing or resetting a persisted sign design on a <see cref="SignAnchor"/> (C04).
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SignEdit(SignAnchor Anchor, SignDesign Design, bool Reset)
{
    public SignAnchor Anchor { get; } = Anchor;
    public SignDesign Design { get; } = Design;
    public bool Reset { get; } = Reset;
}

/// <summary>
/// Registers shelf sign templates, leases live sign previews, and commits per-side shelf signage (C04).
/// </summary>
/// <remarks>
/// <para><b>Modder Use Cases:</b> Replaces ad-hoc <c>TextMesh</c> and quad creation,
/// <c>Resources.FindObjectsOfTypeAll&lt;Font&gt;</c>, late-bound <c>System.Drawing</c> font
/// rasterization, and loose image-pack sign loaders (including content-only background card packs).</para>
/// <para><b>v0.2.0 Implementation Contract:</b> Implemented by
/// <c>DojinshiShop.ModsBase.Adapters.Hshop.SignAdapter</c>. Derives fixture/side/rail anchors and
/// dimensions from indexed geometry via <see cref="World.IEntityIndex"/>, maps pack filenames to
/// stable asset IDs through <see cref="Content.IContentPacks"/>, uses host font handles and a typed
/// raster provider (failing closed to <see cref="PortStatus.Unavailable"/> when absent, with zero
/// <c>System.Drawing</c> assembly probing in mods), exposes <see cref="SignTemplate.HasBakedTitle"/>
/// to prevent double titles, rolls back <see cref="Preview"/> leases cleanly, and persists committed
/// edits through <see cref="World.IModSaveStore"/>.</para>
/// </remarks>
public interface IShelfSigns
{
    /// <summary>Registry of shelf sign background card templates (C04).</summary>
    IContentRegistry<SignTemplate> Templates { get; }

    /// <summary>Leases a reversible live preview of a sign design on a shelf anchor (C04).</summary>
    ILeaseBroker<SignAnchor, SignDesign> Preview { get; }

    /// <summary>Commits or resets a persisted shelf sign design on an anchor (C04).</summary>
    ICommand<SignEdit> Commit { get; }
}
