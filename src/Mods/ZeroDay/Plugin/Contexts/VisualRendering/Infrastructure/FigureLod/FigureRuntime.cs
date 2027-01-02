using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class FigureRuntime
{
    private sealed class Asset(Mesh source, long ticket, Func<Mesh, bool>? matchesLayout = null)
    {
        internal Mesh Source { get; } = source;
        internal long Ticket { get; } = ticket;
        internal Func<Mesh, bool>? MatchesLayout { get; } = matchesLayout;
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
                if (MatchesLayout is not null && !MatchesLayout(Source))
                {
                    Revoked = true;
                }
            }

            return !Revoked;
        }
    }

    private sealed class LodSink(int generation) : IMeshLodSink
    {
        public bool IsCurrent(long ticket, Mesh source) =>
            generation == s_generation && source != null && HasOwner(source);

        public void OnReadbackValidated(long ticket)
        {
            if (generation == s_generation)
            {
                s_probePassed = true;
            }
        }

        public bool TryAccept(long ticket, FigureLodKind kind, Mesh result)
        {
            if (
                generation != s_generation
                || !s_tickets.TryGetValue(ticket, out Asset? asset)
                || asset.Revoked
                || asset.Source == null
                || !HasOwner(asset.Source)
            )
            {
                return false;
            }

            if (kind == FigureLodKind.VisualLod1)
            {
                if (asset.Visual != null)
                {
                    Object.Destroy(asset.Visual);
                }

                asset.Visual = result;
            }
            else
            {
                if (asset.Proxy != null)
                {
                    Object.Destroy(asset.Proxy);
                }

                asset.Proxy = result;
            }

            return true;
        }

        public void Completed(long ticket, PortStatus status)
        {
            if (generation != s_generation)
            {
                return;
            }

            if (status == PortStatus.Faulted)
            {
                s_failed = true;
                s_tickets.Remove(ticket);
                return;
            }

            if (s_tickets.TryGetValue(ticket, out Asset? asset))
            {
                if (status == PortStatus.Stale)
                {
                    EvictAsset(asset);
                    return;
                }

                asset.Complete = true;
                s_probePassed |= asset.Proxy != null || asset.Visual != null;
            }
        }
    }

    private const string ProbePrefab = "fig_fig3d_lilim";
    private const string KnownBuild = "c95b352ac47c4f4d8b9edad85a7afb19";
    private static readonly ManualLogSource s_log = BepInEx.Logging.Logger.CreateLogSource(
        "ZeroDay Figure LOD"
    );
    private static readonly Dictionary<ShelfItem, FigureBinding> s_bindings = [];
    private static readonly Dictionary<Mesh, Asset> s_assets = [];
    private static readonly Dictionary<long, Asset> s_tickets = [];
    private static readonly Dictionary<Register, HashSet<Product>> s_checkout = [];
    private static readonly Dictionary<Product, int> s_mutations = [];
    private static readonly List<FigureBinding> s_swapped = [];
    private static readonly List<ShelfItem> s_expired = [];
    private static readonly List<Mesh> s_unused = [];
    private static readonly List<FigureLodKind> s_kinds = [];
    private static readonly List<long> s_cancelTickets = [];

    private static IModContext? s_context;
    private static IAsyncMeshLodRuntime? s_hostRuntime;
    private static AsyncMeshLodRuntime? s_ownedRuntime;
    private static IAsyncMeshLodRuntime? s_testRuntime;
    private static Func<Mesh, Func<Mesh, bool>?> s_captureLayout = CaptureLayout;
    private static Material? s_shadowMaterial;
    private static int s_generation;
    private static int s_startedFrame;
    private static int s_cursor;
    private static bool s_failed;
    private static bool s_probePassed;
    private static bool s_inspecting;
    private static bool s_proxyRequested;
    private static bool s_visualRequested;
    private static string s_allowCustom = "";

    internal static bool HasBindings => s_bindings.Count != 0;

    internal static void Connect(IModContext context)
    {
        if (!context.Services.TryGet(out IAsyncMeshLodRuntime? runtime) || runtime is null)
        {
            throw new InvalidOperationException(
                "VisualRendering requires trusted IAsyncMeshLodRuntime from ModsBase."
            );
        }

        s_context = context;
        s_hostRuntime = runtime;
        context.OnTeardown(() =>
        {
            if (ReferenceEquals(s_context, context))
            {
                Reset();
                s_context = null;
                s_hostRuntime = null;
            }
        });
    }

    internal static void UseRuntimeForTest(IAsyncMeshLodRuntime? runtime) =>
        s_testRuntime = runtime;

    internal static void UseLayoutCaptureForTest(Func<Mesh, Func<Mesh, bool>?>? capture) =>
        s_captureLayout = capture ?? CaptureLayout;

    private static Func<Mesh, bool>? CaptureLayout(Mesh mesh) =>
        MeshLayoutSnapshot.Capture(mesh) is { } snapshot ? snapshot.Matches : null;

    internal static void BeginCamera(Camera camera, bool proxy, bool visual, string allowCustom)
    {
        Restore();
        s_allowCustom = allowCustom;
        if (!Configure(proxy, visual) || s_failed || s_inspecting || InspectMode.Active != null)
        {
            return;
        }

        try
        {
            IAsyncMeshLodRuntime runtime = ResolveRuntime();
            ShadowBudgetAdapter.ResolveKinds(proxy, visual, s_kinds);
            if (s_kinds.Count == 0)
            {
                return;
            }

            FigureProviderCheck.Request(allowCustom);
            FigureProviderCheck.PumpMainThread();
            runtime.Pump(Time.frameCount);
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
            Fail(error.Message);
        }
    }

    private static IAsyncMeshLodRuntime ResolveRuntime()
    {
        if (s_testRuntime is not null)
        {
            return s_testRuntime;
        }

        if (s_hostRuntime is not null)
        {
            return s_hostRuntime;
        }

        s_ownedRuntime ??= new AsyncMeshLodRuntime(
            Path.Combine(Paths.CachePath, "dsmods_figure_lod"),
            s_log.LogInfo,
            s_log.LogWarning
        );
        return s_ownedRuntime;
    }

    private static IAsyncMeshLodRuntime? ActiveRuntime =>
        s_testRuntime ?? s_hostRuntime ?? s_ownedRuntime;

    private static bool Configure(bool proxy, bool visual)
    {
        if (!proxy && !visual)
        {
            Disable();
            return false;
        }

        IAsyncMeshLodRuntime? runtime = ActiveRuntime;
        if (runtime is not null && (proxy != s_proxyRequested || visual != s_visualRequested))
        {
            if (runtime.HasActiveReadback)
            {
                runtime.Pump(Time.frameCount);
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
                    binding.MaterialsLengthChanged
                    && s_assets.TryGetValue(binding.Original, out Asset? changedAsset)
                )
                {
                    changedAsset.Revoked = true;
                }

                if (IsStaleBinding(shelf, binding, frame))
                {
                    s_expired.Add(shelf!);
                }

                continue;
            }

            binding.LastSeen = frame;
            if (s_assets.TryGetValue(binding.Original, out Asset? asset))
            {
                asset.Seen = frame;
                if (
                    asset.Usable(frame)
                    && s_probePassed
                    && (asset.Proxy != null || asset.Visual != null)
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
                Schedule(binding, frame, proxy, visual);
            }
        }

        Expire(frame);
    }

    private static bool IsStaleBinding(ShelfItem? shelf, FigureBinding binding, int frame) =>
        shelf == null
        || binding.Filter == null
        || binding.Filter.sharedMesh != binding.Original
        || binding.Product == null
        || binding.Product.Variant != binding.Variant
        || binding.MaterialsLengthChanged
        || frame - binding.LastSeen > 90;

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

        Transform? modelPrefab = product.data.prefab.transform.Find("Model");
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
            builtIn
            || (
                providerAsset
                && FigureProviderCheck.IsVerified
                && HasOptIn(allowCustom, product.data.id)
            )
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

        return FigureProviderCheck.IsVerified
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

    private static void Schedule(FigureBinding binding, int frame, bool proxy, bool visual)
    {
        if (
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
        {
            return;
        }

        Mesh source = binding.Original;
        Func<Mesh, bool>? layoutCheck = s_captureLayout(source);
        if (layoutCheck is null)
        {
            return;
        }

        Product product = binding.Product;
        MeshSourceIdentity? identity = IsBuiltIn(product)
            ? new MeshSourceIdentity(
                Application.buildGUID,
                product.data.id,
                product.Variant,
                "Model"
            )
            : null;
        string description =
            $"{product.data.prefab.name}/Model, Unity {Application.unityVersion}, {SystemInfo.operatingSystem}, "
            + $"{SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceVersion}, VB {source.vertexBufferTarget}, "
            + $"IB {source.indexBufferTarget}";
        var request = new MeshLodRequest(
            source,
            proxy,
            visual,
            identity,
            description,
            new LodSink(s_generation)
        );
        PortResult<long> result = ResolveRuntime().TrySubmit(request);
        if (result.Status == PortStatus.Unavailable)
        {
            Fail("Direct3D12 async GPU readback is unavailable.");
            return;
        }

        if (result.IsReady)
        {
            s_startedFrame = frame;
            var asset = new Asset(source, result.Value, layoutCheck) { Seen = frame };
            s_assets.Add(source, asset);
            s_tickets.Add(result.Value, asset);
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
            if (s_bindings.Remove(shelf, out FigureBinding? binding))
            {
                binding.Release();
            }
        }

        s_expired.Clear();
        foreach ((Mesh source, Asset asset) in s_assets)
        {
            if (asset.Revoked || (asset.Complete && frame - asset.Seen > 90) || IsDestroyed(source))
            {
                s_unused.Add(source);
            }
        }

        foreach (Mesh source in s_unused)
        {
            EvictAsset(s_assets[source]);
        }

        s_unused.Clear();
    }

    private static void EvictAsset(Asset asset)
    {
        ActiveRuntime?.Cancel(asset.Ticket);
        Release(asset);
        s_tickets.Remove(asset.Ticket);
        if (
            asset.Source is not null
            && s_assets.TryGetValue(asset.Source, out Asset? current)
            && ReferenceEquals(current, asset)
        )
        {
            s_assets.Remove(asset.Source);
        }
    }

    private static bool IsDestroyed(Mesh mesh) => mesh == null;

    private static void Release(Asset asset)
    {
        if (asset.Proxy != null)
        {
            Object.Destroy(asset.Proxy);
        }

        if (asset.Visual != null)
        {
            Object.Destroy(asset.Visual);
        }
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
        if (ActiveRuntime is not null && register != null && products is not null)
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
        if (ActiveRuntime is null || product == null)
        {
            return null;
        }

        s_mutations.TryGetValue(product, out int depth);
        s_mutations[product] = depth + 1;
        if (
            product.TryGetComponent(out ShelfItem shelf)
            && s_bindings.Remove(shelf, out FigureBinding? binding)
        )
        {
            binding.Release();
            if (geometryChanged && s_assets.TryGetValue(binding.Original, out Asset? asset))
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

    private static void Fail(string detail)
    {
        Reset(keepFailed: true);
        s_failed = true;
        s_log.LogWarning($"Figure GPU readback FAIL. {detail}");
    }

    internal static void Disable()
    {
        if (
            s_ownedRuntime is not null
            || s_bindings.Count > 0
            || s_assets.Count > 0
            || s_tickets.Count > 0
            || s_swapped.Count > 0
            || s_checkout.Count > 0
            || s_mutations.Count > 0
            || !ReferenceEquals(s_shadowMaterial, null)
            || s_proxyRequested
            || s_visualRequested
        )
        {
            Reset();
        }
    }

    internal static void Reset() => Reset(keepFailed: false);

    private static void Reset(bool keepFailed)
    {
        Restore();
        s_generation++;
        if (s_tickets.Count > 0)
        {
            s_cancelTickets.Clear();
            foreach (long ticket in s_tickets.Keys)
            {
                s_cancelTickets.Add(ticket);
            }

            foreach (long ticket in s_cancelTickets)
            {
                ActiveRuntime?.Cancel(ticket);
            }

            s_cancelTickets.Clear();
        }

        if (s_ownedRuntime is not null)
        {
            s_ownedRuntime.Dispose();
            s_ownedRuntime = null;
        }

        foreach (FigureBinding binding in s_bindings.Values)
        {
            binding.Release();
        }

        foreach (Asset asset in s_assets.Values)
        {
            Release(asset);
        }

        if (s_shadowMaterial != null)
        {
            Object.Destroy(s_shadowMaterial);
        }

        s_shadowMaterial = null;
        s_bindings.Clear();
        s_assets.Clear();
        s_tickets.Clear();
        s_checkout.Clear();
        s_mutations.Clear();
        s_cursor = 0;
        s_startedFrame = 0;
        s_inspecting = false;
        s_probePassed = false;
        s_proxyRequested = false;
        s_visualRequested = false;
        s_allowCustom = "";
        FigureProviderCheck.Reset();
        if (!keepFailed)
        {
            s_failed = false;
        }
    }
}
