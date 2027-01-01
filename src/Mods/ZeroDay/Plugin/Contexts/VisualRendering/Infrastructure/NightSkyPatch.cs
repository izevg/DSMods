using DojinshiShop.ZeroDay.Domain.VisualRendering;
using Hshop;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class NightSkyPatch
{
    private static class Properties
    {
        internal static readonly int Exposure = Shader.PropertyToID("_Exposure");
        internal static readonly int Hdri = Shader.PropertyToID("_HdriAmount");
        internal static readonly int MainTexture = Shader.PropertyToID("_MainTex");
    }

    private static Material? s_sky;
    private static float s_exposure;
    private static float s_writtenExposure;
    private static float? s_hdri;
    private static float s_writtenHdri;

    internal static void AfterApply(HsTimeOfDay __instance, float m, bool __runOriginal)
    {
        if (!__runOriginal || VisualRenderingModule.Admission?.IsOpen == false)
        {
            return;
        }

        ApplySky(__instance.sky, __instance.skyBase, m);
    }

    internal static void ApplySky(Material? sky, Material? baseSky, float minute)
    {
        // Setup owns a clone. Only that clone receives the sky-only correction.
        if (sky != s_sky)
        {
            Restore();
        }

        float night = NightSkyPolicy.NightWeight(minute);
        if (
            VisualRenderingModule.DarkenSky?.Value != true
            || sky == null
            || sky == baseSky
            || night == 0f
        )
        {
            // Shipping Apply just refreshed these values on the same sky.
            s_sky = null;
            return;
        }

        s_sky = sky;
        s_exposure = sky.GetFloat(Properties.Exposure);
        s_writtenExposure = NightSkyPolicy.Exposure(s_exposure, night);
        sky.SetFloat(Properties.Exposure, s_writtenExposure);
        s_hdri = null;
        if (sky.HasProperty(Properties.Hdri) && sky.GetTexture(Properties.MainTexture) != null)
        {
            s_hdri = sky.GetFloat(Properties.Hdri);
            s_writtenHdri = NightSkyPolicy.HdriAmount(s_hdri.Value, night);
            sky.SetFloat(Properties.Hdri, s_writtenHdri);
        }
    }

    internal static void Restore()
    {
        Material? sky = s_sky;
        s_sky = null;
        if (sky == null)
        {
            return;
        }

        if (sky.GetFloat(Properties.Exposure).Equals(s_writtenExposure))
        {
            sky.SetFloat(Properties.Exposure, s_exposure);
        }

        if (s_hdri is float hdri && sky.GetFloat(Properties.Hdri).Equals(s_writtenHdri))
        {
            sky.SetFloat(Properties.Hdri, hdri);
        }
    }
}
