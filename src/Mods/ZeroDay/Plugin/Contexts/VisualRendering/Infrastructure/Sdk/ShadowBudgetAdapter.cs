using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Events;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Domain.Sdk.Pipelines;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

[StructLayout(LayoutKind.Auto)]
public readonly record struct ShadowSample(float Authored, float SecondsInside)
{
    public float Authored { get; } = Authored;

    public float SecondsInside { get; } = SecondsInside;
}

internal static class ShadowBudgetAdapter
{
    internal static RegistryKey<FigureLodKind> LodKindsCatalog { get; } =
        new(new NamespacedId("com.dojinshishop.zeroday", "lod-kinds"));

    internal static NamespacedId ShadowProxyKey { get; } =
        new("com.dojinshishop.zeroday", "shadow-proxy");

    internal static NamespacedId VisualLod1Key { get; } =
        new("com.dojinshishop.zeroday", "visual-lod1");

    internal static PipelineKey<ShadowSample, float> IndoorShadowPipeline { get; } =
        new(new NamespacedId("com.dojinshishop.zeroday", "indoor-shadow"));

    private static readonly NamespacedId ShadowProperty = new("modsbase", "shadow-distance");
    private static readonly NamespacedId SharedMeshProperty = new("modsbase", "shared-mesh");
    private static readonly NamespacedId FigureLodOwner = new(
        "com.dojinshishop.zeroday",
        "figure-lod"
    );

    private static IModContext? s_context;
    private static IPipeline<ShadowSample, float>? s_pipeline;
    private static IResourceSlots? s_slots;
    private static IShadowSlot? s_shadowSlot;

    internal static void Connect(IModContext context)
    {
        if (
            !context.Services.TryGet(out IResourceSlots? slots)
            || slots is null
            || !context.Services.TryGet(out IShadowSlot? shadowSlot)
            || shadowSlot is null
        )
        {
            throw new InvalidOperationException(
                "VisualRendering requires trusted IResourceSlots and IShadowSlot from ModsBase."
            );
        }

        IContentRegistry<FigureLodKind> catalog = context.Registries.Define(LodKindsCatalog);
        catalog.Register(ShadowProxyKey, FigureLodKind.ShadowProxy);
        catalog.Register(VisualLod1Key, FigureLodKind.VisualLod1);

        IPipeline<ShadowSample, float> pipeline = context.Pipelines.Define(
            IndoorShadowPipeline,
            static sample => sample.Authored
        );
        pipeline.Add(
            EventPriority.Normal,
            static (sample, next) =>
                RenderBudgetPolicy.IndoorShadowDistance(next(sample), sample.SecondsInside)
        );

        s_context = context;
        s_pipeline = pipeline;
        s_slots = slots;
        s_shadowSlot = shadowSlot;
        context.OnTeardown(() =>
        {
            if (ReferenceEquals(s_context, context))
            {
                s_context = null;
                s_pipeline = null;
                s_slots = null;
                s_shadowSlot = null;
            }
        });
    }

    internal static void ResolveKinds(bool proxy, bool visual, List<FigureLodKind> target)
    {
        target.Clear();
        IModContext? context = s_context;
        if (context is not null)
        {
            IRegistry<NamespacedId, FigureLodKind> frozen = context.Registries.Read(
                LodKindsCatalog
            );
            if (!frozen.IsFrozen)
            {
                return;
            }

            if (proxy && frozen.TryGet(ShadowProxyKey, out FigureLodKind shadowKind))
            {
                target.Add(shadowKind);
            }

            if (visual && frozen.TryGet(VisualLod1Key, out FigureLodKind visualKind))
            {
                target.Add(visualKind);
            }

            return;
        }

        if (proxy)
        {
            target.Add(FigureLodKind.ShadowProxy);
        }

        if (visual)
        {
            target.Add(FigureLodKind.VisualLod1);
        }
    }

    internal static float EvaluateIndoorDistance(float authored, float secondsInside)
    {
        IPipeline<ShadowSample, float>? pipeline = s_pipeline;
        float computed = pipeline is not null
            ? pipeline.Invoke(new ShadowSample(authored, secondsInside))
            : RenderBudgetPolicy.IndoorShadowDistance(authored, secondsInside);
        if (!float.IsFinite(computed))
        {
            return authored;
        }

        return Math.Clamp(computed, 0f, Math.Max(0f, authored));
    }

    internal static bool TryBeginShadowDistance(
        UniversalRenderPipelineAsset urp,
        float authored,
        float secondsInside,
        out float written,
        out Handle handle,
        out long generation
    )
    {
        float cap = EvaluateIndoorDistance(authored, secondsInside);
        IResourceSlots? slots = s_slots;
        IShadowSlot? shadowSlot = s_shadowSlot;
        if (slots is not null && shadowSlot is not null)
        {
            handle = slots.Identify(urp, ShadowProperty);
            ShadowGrant grant = shadowSlot.Begin(handle, authored, cap);
            if (!grant.Accepted)
            {
                written = authored;
                generation = 0;
                return false;
            }

            if (authored.Equals(grant.EffectiveDistance))
            {
                _ = shadowSlot.End(handle, grant.Generation, authored);
                written = authored;
                handle = default;
                generation = 0;
                return false;
            }

            written = grant.EffectiveDistance;
            generation = grant.Generation;
            return true;
        }

        handle = default;
        generation = 0;
        written = cap;
        return !authored.Equals(written);
    }

    internal static bool ShouldRestoreShadowDistance(
        UniversalRenderPipelineAsset urp,
        Handle handle,
        long generation,
        float written,
        float authored,
        out float restoreTo
    )
    {
        IShadowSlot? shadowSlot = s_shadowSlot;
        if (shadowSlot is not null && generation != 0)
        {
            ShadowRestore restore = shadowSlot.End(handle, generation, urp.shadowDistance);
            restoreTo = restore.AuthoredDistance;
            return restore.ShouldRestore;
        }

        restoreTo = authored;
        return urp.shadowDistance.Equals(written);
    }

    internal static bool TryAcquireSharedMesh(MeshFilter filter, out ILease? lease)
    {
        IModContext? context = s_context;
        IResourceSlots? slots = s_slots;
        if (context is null || slots is null)
        {
            lease = null;
            return true;
        }

        Handle handle = slots.Identify(filter, SharedMeshProperty);
        PortResult<ILease?> result = context
            .Leases.For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(handle, FigureLodOwner);
        if (!result.IsReady || result.Value is null)
        {
            lease = null;
            return false;
        }

        lease = result.Value;
        return true;
    }
}
