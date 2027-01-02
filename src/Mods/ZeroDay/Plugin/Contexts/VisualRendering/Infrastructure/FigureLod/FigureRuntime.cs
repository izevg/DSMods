using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;
using Hshop;
using Hshop.Game;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class FigureRuntime
{
    private sealed class Asset(Mesh source, FigureMeshLayout layout, FigureJob job)
    {
        internal Mesh Source { get; } = source;
        internal FigureMeshLayout Layout { get; } = layout;
        internal FigureJob Job { get; } = job;
        internal Mesh? Proxy;
        internal Mesh? Visual;
        internal int Seen;
        internal bool Complete;
        internal int LastChecked = -1;
        internal bool Revoked;

        internal bool Usable(int frame)
        {
            if (LastChecked != frame && !Revoked)
            {
                LastChecked = frame;
                Revoked = !Layout.Matches(Source);
            }

            return !Revoked;
        }
    }

    private const string ProviderGuid = "doujinshop.customitems";
    private const string ProbePrefab = "fig_fig3d_lilim";
    private const string KnownBuild = "c95b352ac47c4f4d8b9edad85a7afb19";
    private static readonly ManualLogSource s_log = BepInEx.Logging.Logger.CreateLogSource(
        "ZeroDay Figure LOD"
    );
    private static readonly Dictionary<ShelfItem, FigureBinding> s_bindings = [];
    private static readonly Dictionary<Mesh, Asset> s_assets = [];
    private static readonly Dictionary<int, Asset> s_tickets = [];
    private static readonly Dictionary<Register, HashSet<Product>> s_checkout = [];
    private static readonly Dictionary<Product, int> s_mutations = [];
    private static readonly List<FigureBinding> s_swapped = [];
    private static readonly List<ShelfItem> s_expired = [];
    private static readonly List<Mesh> s_unused = [];
    private static readonly List<FigureLodKind> s_kinds = [];
    private static FigureWorkers? s_workers;
    private static FigureReadback? s_readback;
    private static Material? s_shadowMaterial;
    private static FigureResult? s_delayed;
    private static int s_generation;
    private static int s_nextTicket;
    private static int s_inputTicket;
    private static int s_startedFrame;
    private static int s_meshFrame = -1;
    private static int s_cursor;
    private static long s_readbackAt;
    private static bool s_failed;
    private static bool s_probePassed;
    private static bool s_inspecting;
    private static bool s_checkProvider;
    private static bool s_validProvider;
    private static bool s_proxyRequested;
    private static bool s_visualRequested;
    private static string s_allowCustom = "";

    internal static bool HasBindings => s_bindings.Count != 0;

    internal static void BeginCamera(Camera camera, bool proxy, bool visual, string allowCustom)
    {
        Restore();
        s_allowCustom = allowCustom;
        if (!Configure(proxy, visual) || s_failed || s_inspecting || InspectMode.Active != null)
        {
            return;
        }

        if (
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12
            || !SystemInfo.supportsAsyncGPUReadback
        )
        {
            Fail("Direct3D12 async GPU readback is unavailable.");
            return;
        }

        try
        {
            s_workers ??= new(Path.Combine(Paths.CachePath, "dsmods_figure_lod"));
            s_kinds.Clear();
            if (proxy)
                s_kinds.Add(FigureLodKind.ShadowProxy);
            if (visual)
                s_kinds.Add(FigureLodKind.VisualLod1);
            CheckProvider(allowCustom);
            Pump();
            if (!s_failed)
            {
                VisitShelves(camera, allowCustom, proxy, visual);
            }
        }
        catch (Exception error)
            when (error
                    is UnityException
                        or ArgumentException
                        or InvalidOperationException
                        or NotSupportedException
            )
        {
            Fail(error.Message, preserveProbe: s_readback?.Submitted == true);
        }
    }

    private static bool Configure(bool proxy, bool visual)
    {
        if (!proxy && !visual)
        {
            Disable();
            return false;
        }

        if (s_workers is not null && (proxy != s_proxyRequested || visual != s_visualRequested))
        {
            if (s_inputTicket != 0)
            {
                Pump();
                return false;
            }

            Reset();
        }

        s_proxyRequested = proxy;
        s_visualRequested = visual;
        return true;
    }

    private static void DiscoverShelves(string allowCustom)
    {
        int count = ShelfItem.Live.Count;
        for (int i = 0; i < Mathf.Min(48, count); i++)
        {
            s_cursor = (s_cursor + 1) % count;
            ShelfItem shelf = ShelfItem.Live[s_cursor];
            if (
                shelf != null
                && !s_bindings.ContainsKey(shelf)
                && Discover(shelf, allowCustom) is { } binding
            )
            {
                s_bindings.Add(shelf, binding);
            }
        }
    }

    private static void VisitShelves(Camera camera, string allowCustom, bool proxy, bool visual)
    {
        int frame = Time.frameCount;
        DiscoverShelves(allowCustom);
        foreach ((ShelfItem shelf, FigureBinding binding) in s_bindings)
        {
            if (!IsAllowed(binding, allowCustom))
            {
                s_expired.Add(shelf);
                continue;
            }

            if (
                !binding.Eligible()
                || s_mutations.ContainsKey(binding.Product)
                || InCheckout(binding.Product)
            )
            {
                if (
                    shelf == null
                    || binding.Filter == null
                    || binding.Filter.sharedMesh != binding.Original
                    || binding.Product == null
                    || binding.Product.Variant != binding.Variant
                    || frame - binding.LastSeen > 90
                )
                {
                    s_expired.Add(shelf!);
                }

                continue;
            }

            binding.LastSeen = frame;
            if (s_assets.TryGetValue(binding.Original, out Asset asset))
            {
                asset.Seen = frame;
                if (
                    s_probePassed
                    && (asset.Proxy != null || asset.Visual != null)
                    && asset.Usable(frame)
                    && binding.Reduced(camera)
                )
                {
                    s_swapped.Add(binding);
                    binding.Swap(
                        visual ? asset.Visual : null,
                        proxy ? asset.Proxy : null,
                        proxy && asset.Proxy != null ? ShadowMaterial() : null
                    );
                }
            }
            else if (binding.Renderer.isVisible && (binding.Reduced(camera) || !s_probePassed))
            {
                Schedule(binding, frame);
            }
        }

        Expire(frame);
    }

    private static FigureBinding? Discover(ShelfItem shelf, string allowCustom)
    {
        Product product = shelf.product;
        if (
            product == null
            || product.data == null
            || product.data.prefab == null
            || product.Format is not (ProductFormat.Figure or ProductFormat.FigureLoose)
            || product.Wrapped
        )
        {
            return null;
        }

        Transform? model = product.transform.Find("Model");
        if (
            model == null
            || !model.TryGetComponent(out MeshFilter filter)
            || filter.sharedMesh == null
            || filter.sharedMesh.isReadable
            || !model.TryGetComponent(out MeshRenderer renderer)
            || model.GetComponentInParent<HsMosaicSphere>() != null
            || model.GetComponentInParent<LODGroup>() != null
            || model.GetComponentInChildren<SkinnedMeshRenderer>(includeInactive: true) != null
        )
        {
            return null;
        }

        Transform prefab = product.data.prefab.transform;
        Transform? modelPrefab = prefab.Find("Model");
        if (
            modelPrefab == null
            || !modelPrefab.TryGetComponent(out MeshFilter template)
            || template.sharedMesh != filter.sharedMesh
        )
        {
            return null;
        }

        bool builtIn = IsBuiltIn(product);
        bool providerAsset = IsProviderAsset(product, filter.sharedMesh);
        return
            builtIn || (providerAsset && s_validProvider && HasOptIn(allowCustom, product.data.id))
            ? new(shelf, filter, renderer) { LastSeen = Time.frameCount }
            : null;
    }

    private static bool IsProviderAsset(Product product, Mesh mesh) =>
        ShopWorld.Extra.TryGetValue(product.data.id, out ProductData external)
        && external == product.data
        && mesh.vertexBufferTarget == GraphicsBuffer.Target.Vertex
        && mesh.indexBufferTarget == GraphicsBuffer.Target.Index;

    internal static bool IsAllowed(FigureBinding binding, string allowCustom)
    {
        Product product = binding.Product;
        if (product == null || product.data == null || product.data.prefab == null)
        {
            return false;
        }

        if (IsBuiltIn(product))
        {
            return true;
        }

        return s_validProvider
            && HasOptIn(allowCustom, product.data.id)
            && binding.Original != null
            && IsProviderAsset(product, binding.Original);
    }

    private static bool IsBuiltIn(Product product) =>
        product.Format == ProductFormat.FigureLoose
        && !ShopWorld.Extra.ContainsKey(product.data.id)
        && string.Equals(Application.buildGUID, KnownBuild, StringComparison.OrdinalIgnoreCase)
        && product.data.prefab.name.StartsWith("fig_fig3d_", StringComparison.Ordinal);

    private static bool HasOptIn(string allowed, string id)
    {
        foreach (string item in allowed.Split(','))
        {
            if (string.Equals(item.Trim(), id, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void CheckProvider(string allowCustom)
    {
        if (s_checkProvider || string.IsNullOrWhiteSpace(allowCustom))
        {
            return;
        }

        s_checkProvider = true;
        if (
            !Chainloader.PluginInfos.TryGetValue(ProviderGuid, out PluginInfo info)
            || info.Metadata.Version != new Version(1, 14, 1)
        )
        {
            return;
        }

        s_workers?.TrySubmit(
            new(
                s_generation,
                0,
                FigureJobStep.Prepare,
                [],
                [],
                [],
                0,
                false,
                default,
                default,
                [],
                null,
                null,
                "",
                info.Location
            )
        );
    }

    private static void Schedule(FigureBinding binding, int frame)
    {
        if (
            s_inputTicket != 0
            || s_tickets.Count >= 32
            || PendingJobs() >= FigureLodPolicy.QueueLimit
            || (
                !s_probePassed
                && (
                    !string.Equals(
                        binding.Product.data.prefab.name,
                        ProbePrefab,
                        StringComparison.Ordinal
                    )
                    || frame <= s_startedFrame
                )
            )
        )
        {
            return;
        }

        Mesh source = binding.Original;
        FigureMeshLayout? layout = FigureMeshLayout.Read(source);
        if (layout is null)
        {
            return;
        }

        Product product = binding.Product;
        byte[]? immutable = IsBuiltIn(product) ? BuiltInKey(product, layout) : null;
        string description =
            $"{product.data.prefab.name}/Model, Unity {Application.unityVersion}, {SystemInfo.operatingSystem}, "
            + $"{SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceVersion}, VB {source.vertexBufferTarget}, "
            + $"IB {source.indexBufferTarget}, {layout.Streams} streams, {layout.Slots.Length} slots";
        var job = new FigureJob(
            s_generation,
            ++s_nextTicket,
            FigureJobStep.Prepare,
            s_kinds.ToArray(),
            layout.Channels,
            layout.Slots,
            layout.VertexCount,
            layout.Wide,
            WorldRenderScope.Point(layout.Bounds.min),
            WorldRenderScope.Point(layout.Bounds.max),
            layout.Signature,
            immutable,
            null,
            description,
            null
        );
        if (s_workers?.TrySubmit(job) == true)
        {
            var asset = new Asset(source, layout, job) { Seen = frame };
            s_assets.Add(source, asset);
            s_tickets.Add(job.Ticket, asset);
            s_inputTicket = job.Ticket;
        }
    }

    private static byte[] BuiltInKey(Product product, FigureMeshLayout layout)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8);
        writer.Write(Application.buildGUID);
        writer.Write(product.data.id);
        writer.Write(product.Variant);
        writer.Write("Model");
        writer.Write(layout.Signature.Length);
        writer.Write(layout.Signature);
        return data.ToArray();
    }

    private static int PendingJobs()
    {
        int count = 0;
        foreach (Asset asset in s_tickets.Values)
        {
            if (!asset.Complete)
            {
                count++;
            }
        }

        return count;
    }

    private static void Pump()
    {
        if (!PumpInput() || s_workers is null)
        {
            return;
        }

        if (s_delayed is { } delayed)
        {
            if (s_meshFrame == Time.frameCount)
            {
                return;
            }

            s_delayed = null;
            Accept(delayed);
        }

        while (s_workers.TryReceive(out FigureResult? result) && result is not null)
        {
            if (result.Notice == FigureNotice.MeshReady && s_meshFrame == Time.frameCount)
            {
                s_delayed = result;
                return;
            }

            Accept(result);
            if (s_failed)
            {
                return;
            }
        }
    }

    private static bool PumpInput()
    {
        if (s_readback is not { } readback)
        {
            return true;
        }

        if (readback.Failed)
        {
            Fail($"GPU readback failed after {readback.ElapsedMs} ms.");
            return false;
        }

        if (
            readback.Data is { } bytes
            && s_tickets.TryGetValue(readback.Ticket, out Asset asset)
            && s_workers?.TrySubmit(asset.Job with { Step = FigureJobStep.Decode, Streams = bytes })
                == true
        )
        {
            s_readback = null;
        }

        return true;
    }

    private static void Accept(FigureResult result)
    {
        if (result.Generation != s_generation)
        {
            return;
        }

        if (result.Notice == FigureNotice.CustomProviderVerified)
        {
            s_validProvider = true;
        }

        if (result.Notice == FigureNotice.Failed)
        {
            Fail(result.Message ?? "Unknown figure LOD failure.");
            return;
        }

        if (!s_tickets.TryGetValue(result.Ticket, out Asset asset))
        {
            return;
        }

        switch (result.Notice)
        {
            case FigureNotice.RequestReadback:
                StartReadback(asset, result.Ticket);
                break;
            case FigureNotice.InputValidated:
                s_probePassed = true;
                s_inputTicket = 0;
                s_log.LogInfo(
                    $"GPU readback PASS in {Time.frameCount - s_startedFrame} frames, "
                        + $"{(Stopwatch.GetTimestamp() - s_readbackAt) * 1000 / Stopwatch.Frequency} ms."
                );
                break;
            case FigureNotice.MeshReady:
                Publish(result, asset);
                break;
            case FigureNotice.Complete:
                asset.Complete = true;
                s_probePassed |= asset.Proxy != null || asset.Visual != null;
                if (s_inputTicket == result.Ticket)
                    s_inputTicket = 0;
                break;
        }
    }

    private static void StartReadback(Asset asset, int ticket)
    {
        if (asset.Source == null || !HasOwner(asset.Source))
        {
            CancelPendingAsset(asset, ticket);
            return;
        }

        s_startedFrame = Time.frameCount;
        s_readbackAt = Stopwatch.GetTimestamp();
        s_log.LogInfo(
            $"Probing {asset.Job.Description}, {string.Join("/", asset.Layout.LogicalBytes)} bytes."
        );
        s_readback = new(ticket, asset.Layout);
        if (
            !s_readback.Request(
                asset.Source,
                () => s_workers?.TryMarkReadback(asset.Job.Description) == true
            )
        )
        {
            bool submitted = s_readback.Submitted;
            if (!submitted)
            {
                s_workers?.ClearReadbackMarker();
                s_readback = null;
            }

            Fail("A vertex or index buffer could not be read.", preserveProbe: submitted);
        }
    }

    private static void CancelPendingAsset(Asset asset, int ticket)
    {
        if (s_inputTicket == ticket)
        {
            s_inputTicket = 0;
        }

        s_tickets.Remove(ticket);
        if (
            asset.Source is not null
            && s_assets.TryGetValue(asset.Source, out Asset current)
            && ReferenceEquals(current, asset)
        )
        {
            s_assets.Remove(asset.Source);
        }

        Release(asset);
        s_workers?.ClearReadbackMarker();
    }

    private static void Publish(FigureResult result, Asset asset)
    {
        FigureGeometry? geometry = result.Geometry;
        if (geometry is null || !asset.Usable(Time.frameCount) || !HasOwner(asset.Source))
        {
            return;
        }

        s_meshFrame = Time.frameCount;
        Mesh mesh = FigureUnityMesh.Build(geometry, result.Kind, asset.Layout.Bounds);
        if (result.Kind == FigureLodKind.VisualLod1)
        {
            if (asset.Visual != null)
                Object.Destroy(asset.Visual);
            asset.Visual = mesh;
        }
        else
        {
            if (asset.Proxy != null)
                Object.Destroy(asset.Proxy);
            asset.Proxy = mesh;
        }
    }

    private static bool HasOwner(Mesh source)
    {
        foreach (FigureBinding binding in s_bindings.Values)
        {
            if (
                binding.Original == source
                && IsAllowed(binding, s_allowCustom)
                && binding.Eligible()
                && !s_mutations.ContainsKey(binding.Product)
                && !InCheckout(binding.Product)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static Material? ShadowMaterial()
    {
        if (s_shadowMaterial != null)
        {
            return s_shadowMaterial;
        }

        Shader shader = Shader.Find("Hidden/ZeroDay/FigureShadowCaster");
        if (shader == null)
        {
            shader = Shader.Find("Universal Render Pipeline/Lit");
        }
        if (shader == null || !shader.isSupported)
        {
            return null;
        }

        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        if (material.FindPass("ShadowCaster") < 0)
        {
            Object.Destroy(material);
            return null;
        }

        s_shadowMaterial = material;
        return material;
    }

    private static void Expire(int frame)
    {
        foreach (ShelfItem shelf in s_expired)
        {
            if (s_bindings.Remove(shelf, out FigureBinding binding))
            {
                binding.Release();
            }
        }

        s_expired.Clear();
        foreach ((Mesh source, Asset asset) in s_assets)
        {
            if (
                (asset.Complete && (asset.Revoked || frame - asset.Seen > 90))
                || (
                    IsDestroyed(source)
                    && (s_readback is null || s_readback.Ticket != asset.Job.Ticket)
                )
            )
            {
                s_unused.Add(source);
            }
        }

        foreach (Mesh source in s_unused)
        {
            Asset asset = s_assets[source];
            Release(asset);
            if (s_inputTicket == asset.Job.Ticket)
            {
                s_inputTicket = 0;
            }

            s_tickets.Remove(asset.Job.Ticket);
            s_assets.Remove(source);
        }

        s_unused.Clear();
    }

    private static bool IsDestroyed(Mesh mesh) => mesh == null;

    private static void Release(Asset asset)
    {
        if (asset.Proxy != null)
            Object.Destroy(asset.Proxy);
        if (asset.Visual != null)
            Object.Destroy(asset.Visual);
    }

    private static bool InCheckout(Product product)
    {
        foreach (HashSet<Product> products in s_checkout.Values)
        {
            if (products.Contains(product))
            {
                return true;
            }
        }

        return false;
    }

    internal static void Checkout(Register register, IEnumerable<Product>? products)
    {
        Restore();
        if (s_workers is not null && register != null && products is not null)
        {
            s_checkout[register] = new(products);
        }
    }

    internal static void ClearCheckout(Register? register)
    {
        if (register is not null)
        {
            s_checkout.Remove(register);
        }
    }

    internal static void Inspection(bool active)
    {
        Restore();
        if (active)
        {
            IndoorBudgetLease.InvalidateAtlas();
        }

        s_inspecting = active;
    }

    internal static Product? BeginMutation(Product? product, bool geometryChanged = false)
    {
        Restore();
        if (s_workers is null || product == null)
        {
            return null;
        }

        s_mutations.TryGetValue(product, out int depth);
        s_mutations[product] = depth + 1;
        if (
            product.TryGetComponent(out ShelfItem shelf)
            && s_bindings.Remove(shelf, out FigureBinding binding)
        )
        {
            binding.Release();
            if (geometryChanged && s_assets.TryGetValue(binding.Original, out Asset asset))
            {
                asset.Revoked = true;
            }
        }

        return product;
    }

    internal static void EndMutation(Product? product)
    {
        Restore();
        if (product is null || !s_mutations.TryGetValue(product, out int depth))
        {
            return;
        }

        if (depth == 1)
        {
            s_mutations.Remove(product);
        }
        else
        {
            s_mutations[product] = depth - 1;
        }
    }

    internal static void Restore()
    {
        foreach (FigureBinding binding in s_swapped)
        {
            binding.Restore();
        }

        s_swapped.Clear();
    }

    private static void Fail(string detail, bool preserveProbe = true)
    {
        Reset(preserveProbe: preserveProbe);
        s_failed = true;
        s_log.LogWarning($"Figure GPU readback FAIL. {detail}");
    }

    internal static void Disable()
    {
        if (s_workers is not null)
            Reset();
    }

    internal static void Reset() => Reset(preserveProbe: false);

    private static void Reset(bool preserveProbe)
    {
        Restore();
        s_generation++;
        FigureWorkers? workers = s_workers;
        Action? released =
            !preserveProbe && workers is not null ? workers.ReleaseProbeAfterCallbacks : null;
        s_readback?.Cancel(released);
        workers?.Cancel(clearMarkerOnStop: !preserveProbe && s_readback is null);
        s_readback = null;
        s_workers = null;
        s_delayed = null;
        foreach (FigureBinding binding in s_bindings.Values)
            binding.Release();
        foreach (Asset asset in s_assets.Values)
            Release(asset);
        if (s_shadowMaterial != null)
            Object.Destroy(s_shadowMaterial);
        s_shadowMaterial = null;
        s_bindings.Clear();
        s_assets.Clear();
        s_tickets.Clear();
        s_checkout.Clear();
        s_mutations.Clear();
        s_inputTicket = 0;
        s_meshFrame = -1;
        s_cursor = 0;
        s_startedFrame = 0;
        s_inspecting = false;
        s_probePassed = false;
        s_checkProvider = false;
        s_validProvider = false;
        s_allowCustom = "";
        if (!preserveProbe)
        {
            s_failed = false;
        }
    }
}
