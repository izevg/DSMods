using DojinshiShop.ZeroDay.Domain.VisualRendering;
using Hshop.Build;
using Hshop.Exterior;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityEngine.Rendering.Universal;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class IndoorBudgetLease
{
    private static UniversalRenderPipelineAsset? s_urp;
    private static IndoorBudget s_authored;
    private static IndoorBudget s_written;
    private static QualityPreset s_quality;
    private static bool s_atlasFits;

    internal static bool Active => s_urp != null;

    internal static void Update(UniversalRenderPipelineAsset? urp, bool inside)
    {
        if (s_urp != urp || !inside)
        {
            Restore();
        }

        if (urp == null || !inside)
        {
            return;
        }

        IndoorBudget current = Read(urp);
        QualityPreset quality = HsQuality.Current;
        s_authored = s_urp == null ? current : Reconcile(urp, current, quality);
        s_quality = quality;
        s_urp = urp;
        if (InspectMode.Active != null)
        {
            s_atlasFits = false;
        }

        s_written = RenderBudgetPolicy.InRoom(s_authored);
        s_written = WithAtlas(
            s_written,
            ShadowAtlasPolicy.Atlas(s_authored.AtlasResolution, 0, s_atlasFits)
        );
        Apply(urp, current, s_written);
    }

    internal static void InvalidateAtlas()
    {
        s_atlasFits = false;
        ObserveAtlas(0, known: false);
    }

    internal static void ObserveAtlas(int tiles, bool known)
    {
        UniversalRenderPipelineAsset? urp = s_urp;
        if (urp == null)
        {
            return;
        }

        s_atlasFits = known && tiles <= 64;
        IndoorBudget current = Read(urp);
        s_authored = Reconcile(urp, current, HsQuality.Current);
        s_quality = HsQuality.Current;
        s_written = WithAtlas(
            RenderBudgetPolicy.InRoom(s_authored),
            ShadowAtlasPolicy.Atlas(s_authored.AtlasResolution, tiles, known)
        );
        Apply(urp, current, s_written);
    }

    private static IndoorBudget WithAtlas(IndoorBudget budget, int atlas) =>
        new(
            atlas,
            budget.LightsPerObject,
            budget.ShadowSlots,
            budget.MovingReflectionInterval,
            budget.StillReflectionInterval
        );

    internal static void Restore()
    {
        UniversalRenderPipelineAsset? urp = s_urp;
        if (urp is null)
        {
            return;
        }

        s_urp = null;
        s_atlasFits = false;
        if (urp)
        {
            IndoorBudget current = Read(urp);
            Apply(urp, current, Reconcile(urp, current, HsQuality.Current));
        }
        else
        {
            RestoreStatics();
        }
    }

    private static IndoorBudget Read(UniversalRenderPipelineAsset urp) =>
        new(
            urp.additionalLightsShadowmapResolution,
            urp.maxAdditionalLightsCount,
            HsRenderBudget.ShadowSlotsOverride,
            PlanarReflection.InsideInterval,
            PlanarReflection.StillInterval
        );

    private static IndoorBudget Reconcile(
        UniversalRenderPipelineAsset urp,
        IndoorBudget current,
        QualityPreset quality
    )
    {
        // A preset can write the same value as our cap (e.g. Medium's six lights).
        bool presetChanged = quality != s_quality;
        bool pipelinePresetChanged = presetChanged && HsQuality.Urp == urp;
        return new(
            !pipelinePresetChanged && current.AtlasResolution == s_written.AtlasResolution
                ? s_authored.AtlasResolution
                : current.AtlasResolution,
            !pipelinePresetChanged && current.LightsPerObject == s_written.LightsPerObject
                ? s_authored.LightsPerObject
                : current.LightsPerObject,
            current.ShadowSlots == s_written.ShadowSlots
                ? s_authored.ShadowSlots
                : current.ShadowSlots,
            !presetChanged && current.MovingReflectionInterval == s_written.MovingReflectionInterval
                ? s_authored.MovingReflectionInterval
                : current.MovingReflectionInterval,
            current.StillReflectionInterval == s_written.StillReflectionInterval
                ? s_authored.StillReflectionInterval
                : current.StillReflectionInterval
        );
    }

    private static void Apply(
        UniversalRenderPipelineAsset urp,
        IndoorBudget current,
        IndoorBudget target
    )
    {
        if (current.AtlasResolution != target.AtlasResolution)
        {
            urp.additionalLightsShadowmapResolution = target.AtlasResolution;
        }

        if (current.LightsPerObject != target.LightsPerObject)
        {
            urp.maxAdditionalLightsCount = target.LightsPerObject;
        }

        HsRenderBudget.ShadowSlotsOverride = target.ShadowSlots;
        PlanarReflection.InsideInterval = target.MovingReflectionInterval;
        PlanarReflection.StillInterval = target.StillReflectionInterval;
    }

    private static void RestoreStatics()
    {
        if (HsRenderBudget.ShadowSlotsOverride == s_written.ShadowSlots)
        {
            HsRenderBudget.ShadowSlotsOverride = s_authored.ShadowSlots;
        }

        if (
            HsQuality.Current == s_quality
            && PlanarReflection.InsideInterval == s_written.MovingReflectionInterval
        )
        {
            PlanarReflection.InsideInterval = s_authored.MovingReflectionInterval;
        }

        if (PlanarReflection.StillInterval == s_written.StillReflectionInterval)
        {
            PlanarReflection.StillInterval = s_authored.StillReflectionInterval;
        }

        s_authored = default;
        s_written = default;
    }
}
