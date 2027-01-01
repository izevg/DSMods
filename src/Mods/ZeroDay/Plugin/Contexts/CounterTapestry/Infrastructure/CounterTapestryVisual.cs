using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Ownership;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry.Application;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

internal static class CounterTapestryVisual
{
    internal const string ChildName = "RolledTapestryCounterVisual";

    private static readonly WeakOwnerTable<Product, StagedRoll> Rolls = new(
        UnityObjectGuard.IsLive
    );
    private static readonly RolledTapestryMeshCache Meshes = new();
    private static RenderResourceOwner? s_resources;
    private static Material? s_darkTrim;
    private static long s_epoch;

    private sealed record StagedRoll(
        Register Register,
        CheckoutSession Session,
        ProductData? Data,
        Texture? Cover,
        Texture? Skin,
        Vector4 Uv,
        TapestryLease Lease,
        Func<bool> BindingIsCurrent
    )
    {
        internal bool Matches(Product product) =>
            ReferenceEquals(Data, product.data)
            && ReferenceEquals(Cover, product.data?.cover)
            && ReferenceEquals(Skin, product.data?.skin)
            && Uv == product.frontUV
            && BindingIsCurrent();
    }

    internal static void Activate(TeardownScope scope)
    {
        s_epoch++;
        scope.Register(ReleaseResources);
        scope.Register(static () => Rolls.Drain(static roll => roll.Lease.Dispose()));
    }

    private static void ReleaseResources()
    {
        var resources = s_resources;
        s_resources = null;
        s_darkTrim = null;
        using var cleanup = new TeardownScope();
        if (resources is not null)
        {
            cleanup.Register(resources.Dispose);
        }
        cleanup.Register(Meshes.Clear);
    }

    internal static bool IsStaged(Product? product, Register register, CheckoutSession session) =>
        product != null
        && product.Format == ProductFormat.Tapestry
        && OwnedRoll(product, register, session) is { } roll
        && roll.Matches(product);

    private static StagedRoll? OwnedRoll(
        Product product,
        Register register,
        CheckoutSession session
    ) =>
        Rolls.TryGet(product, s_epoch, out StagedRoll? roll)
        && roll is not null
        && ReferenceEquals(roll.Register, register)
        && ReferenceEquals(roll.Session, session)
            ? roll
            : null;

    internal static bool Owns(Product? product, Register register, CheckoutSession session) =>
        product != null && OwnedRoll(product, register, session) is not null;

    internal static bool TryApplyRolledVisual(
        Product product,
        Register register,
        CheckoutSession session
    )
    {
        if (product == null)
        {
            return false;
        }

        Rolls.Sweep(static roll => roll.Lease.Dispose());
        if (Rolls.TryGet(product, s_epoch, out _))
        {
            return IsStaged(product, register, session);
        }

        if (
            product.Format != ProductFormat.Tapestry
            || !ValidUv(product.frontUV)
            || !ValidScale(product.transform.lossyScale)
        )
        {
            return false;
        }

        Renderer[] renderers = product.GetComponentsInChildren<Renderer>(includeInactive: true);
        if (
            FindCover(product, renderers) is not { } selected
            || !TryB2Collider(product, out BoxCollider? box)
        )
        {
            return false;
        }

        Renderer[] participating = renderers.Where(Participates).ToArray();
        if (!CompatibleLods(product, participating))
        {
            return false;
        }

        var render = new UnityRenderPort(
            product,
            participating,
            box!,
            selected.Material,
            selected.Block
        );
        return AddRoll(product, register, session, render);
    }

    private static bool AddRoll(
        Product product,
        Register register,
        CheckoutSession session,
        UnityRenderPort render
    )
    {
        Vector4 uv = product.frontUV;
        TapestryLease? lease = new(render, (uv.x, uv.y, uv.z, uv.w));
        try
        {
            Rolls.Add(
                product,
                s_epoch,
                new StagedRoll(
                    register,
                    session,
                    product.data,
                    product.data?.cover,
                    product.data?.skin,
                    uv,
                    lease,
                    render.BindingIsCurrent!
                )
            );
            lease = null;
            return true;
        }
        finally
        {
            lease?.Dispose();
        }
    }

    private static bool ValidScale(Vector3 scale) =>
        MathF.Abs(scale.x - 1f) <= 0.001f
        && MathF.Abs(scale.y - 1f) <= 0.001f
        && MathF.Abs(scale.z - 1f) <= 0.001f;

    private static bool Participates(Renderer? renderer) =>
        renderer != null
        && renderer is MeshRenderer
        && !string.Equals(renderer.transform.name, ChildName, StringComparison.Ordinal);

    private static bool CompatibleLods(Product product, Renderer[] participating)
    {
        if (!product.TryGetComponent(out LODGroup group) || !group.enabled)
        {
            return true;
        }

        return group
            .GetLODs()
            .All(lod =>
                lod.renderers is not null
                && lod.renderers.All(renderer =>
                    renderer == null || participating.Contains(renderer)
                )
            );
    }

    private static bool ValidUv(Vector4 uv)
    {
        const float scale = 10000f;
        return uv.x >= 0f
            && uv.y >= 0f
            && uv.z <= 1f
            && uv.w <= 1f
            && uv.x < uv.z
            && uv.y < uv.w
            && MathF.Round(uv.x * scale) < MathF.Round(uv.z * scale)
            && MathF.Round(uv.y * scale) < MathF.Round(uv.w * scale);
    }

    private static bool TryB2Collider(Product product, out BoxCollider? selected)
    {
        selected = null;
        foreach (BoxCollider box in product.GetComponentsInChildren<BoxCollider>())
        {
            if (box == null || !box.enabled || box.isTrigger)
            {
                continue;
            }

            // The prefab's picking box includes the rods, beyond ProductFormats.Size.
            // Only replace a single solid box whose local geometry matches product space.
            Vector3 size = box.size;
            if (
                selected != null
                || !Aligned(product.transform, box.transform)
                || !Finite(box.center)
                || !Finite(size)
                || size.x <= 0f
                || size.y <= 0f
                || size.z <= 0f
            )
            {
                return false;
            }

            selected = box;
        }

        return selected != null;
    }

    private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool Aligned(Transform root, Transform collider)
    {
        for (Transform? current = collider; current != null; current = current.parent)
        {
            if (current == root)
            {
                return true;
            }

            if (
                current.localPosition != Vector3.zero
                || current.localRotation != Quaternion.identity
                || current.localScale != Vector3.one
            )
            {
                return false;
            }
        }

        return false;
    }

    internal static void RestoreUnrolledVisual(
        Product? product,
        Register register,
        CheckoutSession session
    )
    {
        Rolls.Sweep(static roll => roll.Lease.Dispose());
        if (
            product != null
            && OwnedRoll(product, register, session) is { } state
            && Rolls.Evict(product)
        )
        {
            state.Lease.Dispose();
        }
    }

    private static (Material Material, MaterialPropertyBlock? Block)? FindCover(
        Product product,
        Renderer[] renderers
    )
    {
        Renderer preferred = product.coverRenderer;
        if (renderers.Contains(preferred) && CanReadCover(preferred))
        {
            Material[] materials = preferred.sharedMaterials;
            int slot = product.coverSlot;
            if (slot >= 0 && slot < materials.Length)
            {
                Material material = materials[slot];
                if (material != null && material.shader != null)
                {
                    return ReadCover(preferred, material, slot);
                }
            }
        }

        foreach (Renderer renderer in renderers)
        {
            if (!CanReadCover(renderer))
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            for (int slot = 0; slot < materials.Length; slot++)
            {
                Material material = materials[slot];
                if (
                    material != null
                    && material.shader != null
                    && (
                        NamedCover(material.name)
                        || MatchesArtwork(product.data, material.mainTexture)
                    )
                )
                {
                    return ReadCover(renderer, material, slot);
                }
            }
        }

        return null;
    }

    private static bool CanReadCover(Renderer renderer) =>
        Participates(renderer)
        && renderer.enabled
        && renderer.gameObject.activeInHierarchy
        && renderer.TryGetComponent<MeshFilter>(out var filter)
        && filter.sharedMesh != null;

    private static (Material Material, MaterialPropertyBlock? Block) ReadCover(
        Renderer renderer,
        Material material,
        int slot
    )
    {
        var block = new MaterialPropertyBlock();
        // Unity uses the slot block in preference to the renderer-wide block.
        renderer.GetPropertyBlock(block, slot);
        if (block.isEmpty)
        {
            renderer.GetPropertyBlock(block);
        }

        return (material, block.isEmpty ? null : block);
    }

    private static bool NamedCover(string name) =>
        name.StartsWith(Product.CoverMaterialName, StringComparison.Ordinal);

    private static bool MatchesArtwork(ProductData? data, Texture? texture) =>
        data != null && texture != null && (texture == data.cover || texture == data.skin);

    private static Material FindTrim(Material cover, Product product, Renderer[] renderers)
    {
        if (
            product.coverRenderer != null
            && NonCoverMaterial(product.coverRenderer, cover) is { } trim
        )
        {
            return trim;
        }

        foreach (Renderer renderer in renderers)
        {
            if (renderer != null && NonCoverMaterial(renderer, cover) is { } material)
            {
                return material;
            }
        }

        if (s_darkTrim == null)
        {
            s_resources ??= new RenderResourceOwner(GameResourceRetirement.Instance);
            s_darkTrim = s_resources.Own(
                new Material(cover.shader)
                {
                    name = "Rolled tapestry PVC",
                    hideFlags = HideFlags.DontSave,
                    color = new Color(0.065f, 0.065f, 0.065f),
                }
            );
            if (s_darkTrim.HasProperty("_Smoothness"))
            {
                s_darkTrim.SetFloat("_Smoothness", 0.2f);
            }
        }
        return s_darkTrim;
    }

    private static Material? NonCoverMaterial(Renderer renderer, Material cover)
    {
        foreach (Material material in renderer.sharedMaterials)
        {
            if (
                material != null
                && material != cover
                && material.shader != null
                && !NamedCover(material.name)
            )
            {
                return material;
            }
        }
        return null;
    }

    private sealed class UnityRenderPort(
        Product product,
        Renderer[] renderers,
        BoxCollider box,
        Material cover,
        MaterialPropertyBlock? coverBlock
    ) : ITapestryRenderPort
    {
        internal Func<bool>? BindingIsCurrent { get; private set; }

        [SuppressMessage(
            "Design",
            "CA1031",
            Justification = "Preserve both a visual installation failure and a resource cleanup failure."
        )]
        [SuppressMessage(
            "Reliability",
            "CA2000",
            Justification = "The returned state owns a successful binding. Failed binding disposes locally."
        )]
        public IDisposable Bind((int U0, int V0, int U1, int V1) frontUv)
        {
            var state = new RolledTapestryState(product, renderers, box);
            try
            {
                Material trim = FindTrim(cover, product, renderers);
                MeshRenderer renderer = state.CreateVisual(
                    product,
                    cover,
                    trim,
                    coverBlock,
                    () => Meshes.Acquire(frontUv)
                );
                state.UseRolledGeometry(renderer);
                var binding = new RollBinding(product, renderer, box);
                BindingIsCurrent = binding.Matches;
                return state;
            }
            catch (Exception primary)
            {
                try
                {
                    state.Dispose();
                }
                catch (Exception cleanup)
                {
                    throw new AggregateException(primary, cleanup);
                }

                throw;
            }
        }
    }

    private sealed class RollBinding(Product product, MeshRenderer renderer, BoxCollider box)
    {
        private const float LossyScaleTolerance = 0.001f;
        private const float LocalTolerance = 1e-4f;
        private const float LocalRotationToleranceDegrees = 0.05f;

        private readonly Transform _parent = product.transform;
        private readonly Vector3 _scale = product.transform.lossyScale;
        private readonly MeshFilter _filter = renderer.GetComponent<MeshFilter>();
        private readonly Mesh _mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
        private readonly Material[] _materials = renderer.sharedMaterials;
        private readonly (Vector3 Center, Vector3 Size) _box = (box.center, box.size);

        internal bool Matches() =>
            product != null
            && WithinTolerance(product.transform.lossyScale, _scale, LossyScaleTolerance)
            && renderer != null
            && renderer.enabled
            && renderer.gameObject.activeInHierarchy
            && ReferenceEquals(renderer.transform.parent, _parent)
            && WithinTolerance(renderer.transform.localPosition, Vector3.zero, LocalTolerance)
            && Quaternion.Angle(renderer.transform.localRotation, Quaternion.identity)
                <= LocalRotationToleranceDegrees
            && WithinTolerance(renderer.transform.localScale, Vector3.one, LocalTolerance)
            && _filter != null
            && ReferenceEquals(renderer.GetComponent<MeshFilter>(), _filter)
            && UnityObjectGuard.IsLive(_mesh)
            && ReferenceEquals(_filter.sharedMesh, _mesh)
            && renderer.sharedMaterials.SequenceEqual(_materials)
            && box != null
            && box.enabled
            && !box.isTrigger
            && Aligned(_parent, box.transform)
            && WithinTolerance(box.center, _box.Center, LocalTolerance)
            && WithinTolerance(box.size, _box.Size, LocalTolerance);

        private static bool WithinTolerance(Vector3 actual, Vector3 expected, float tolerance) =>
            MathF.Abs(actual.x - expected.x) <= tolerance
            && MathF.Abs(actual.y - expected.y) <= tolerance
            && MathF.Abs(actual.z - expected.z) <= tolerance;
    }
}
