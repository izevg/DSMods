using System;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Hshop;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.Contexts.CounterTapestry;

internal sealed class RolledTapestryState : IDisposable
{
    private readonly TeardownScope _scope = new();
    private readonly Product _product;
    private readonly LODGroup? _lodGroup;
    private readonly BoxCollider _box;
    private readonly Renderer[] _originalRenderers;

    internal RolledTapestryState(Product product, Renderer[] renderers, BoxCollider box)
    {
        _product = product;
        _originalRenderers = renderers;
        _box = box;
        product.TryGetComponent(out _lodGroup);
    }

    internal MeshRenderer CreateVisual(
        Product product,
        Material cover,
        Material trim,
        MaterialPropertyBlock? coverBlock,
        Func<(Mesh Mesh, Action? Release)> acquireMesh
    )
    {
        var child = new GameObject(CounterTapestryVisual.ChildName)
        {
            layer = product.gameObject.layer,
        };
        Transform owner = product.transform;
        _scope.Register(() => ClearChild(child, owner));
        child.transform.SetParent(owner, worldPositionStays: false);
        var filter = child.AddComponent<MeshFilter>();
        var renderer = child.AddComponent<MeshRenderer>();
        ProceduralMeshBinding binding = child.AddComponent<ProceduralMeshLifetime>().Binding;
        _scope.Register(() =>
        {
            if (OwnsChild(child, owner))
            {
                binding.Dispose();
            }
        });
        var target = new MeshBindingTarget(filter, renderer, [cover, trim])
        {
            OwnsRendererPropertyBlocks = true,
            PropertyBlocks = [coverBlock, TrimColor(trim)],
        };
        var (mesh, release) = acquireMesh();
        binding.BindShared(mesh, target, release);
        BindCollider(mesh.bounds);
        Product.ConfigureRenderer(renderer, castShadows: true);
        return renderer;
    }

    internal void UseRolledGeometry(MeshRenderer rolled)
    {
        foreach (Renderer renderer in _originalRenderers)
        {
            if (renderer != null && renderer is MeshRenderer && renderer.enabled)
            {
                Transform originalParent = renderer.transform.parent;
                _scope.Register(() => RestoreRenderer(renderer, originalParent));
                renderer.enabled = false;
            }
        }

        if (_lodGroup != null && _lodGroup.enabled && _product != null)
        {
            BindLods(_lodGroup, rolled);
        }
    }

    public void Dispose() => _scope.Dispose();

    private void BindCollider(Bounds written)
    {
        Vector3 center = _box.center;
        Vector3 size = _box.size;
        Transform parent = _box.transform.parent;
        _scope.Register(() =>
        {
            if (_box != null && ReferenceEquals(_box.transform.parent, parent))
            {
                if (_box.center.Equals(written.center))
                {
                    _box.center = center;
                }

                if (_box.size.Equals(written.size))
                {
                    _box.size = size;
                }
            }
        });
        _box.center = written.center;
        _box.size = written.size;
    }

    private void BindLods(LODGroup group, MeshRenderer rolled)
    {
        LOD[] original = group.GetLODs();
        float originalSize = group.size;
        Vector3 originalCenter = group.localReferencePoint;
        float writtenSize = originalSize;
        Vector3 writtenCenter = originalCenter;
        _scope.Register(() =>
        {
            if (group != null && OwnsLods(group, rolled))
            {
                bool ownsSize = MathF.Abs(group.size - writtenSize) <= 1e-5f;
                bool ownsCenter =
                    (group.localReferencePoint - writtenCenter).sqrMagnitude <= 1e-10f;
                group.SetLODs(original);
                if (ownsSize)
                {
                    group.size = originalSize;
                }

                if (ownsCenter)
                {
                    group.localReferencePoint = originalCenter;
                }
            }
        });
        group.SetLODs([new LOD(0.01f, [rolled])]);
        group.RecalculateBounds();
        writtenSize = group.size;
        writtenCenter = group.localReferencePoint;
    }

    private static bool OwnsLods(LODGroup group, MeshRenderer rolled)
    {
        LOD[] slots = group.GetLODs();
        return slots.Length == 1
            && slots[0].renderers is { Length: 1 }
            && MathF.Abs(slots[0].screenRelativeTransitionHeight - 0.01f) < 1e-5f
            && ReferenceEquals(slots[0].renderers[0], rolled);
    }

    private static void RestoreRenderer(Renderer renderer, Transform originalParent)
    {
        if (
            renderer != null
            && !renderer.enabled
            && ReferenceEquals(renderer.transform.parent, originalParent)
        )
        {
            renderer.enabled = true;
        }
    }

    private static bool OwnsChild(GameObject child, Transform owner) =>
        child != null && ReferenceEquals(child.transform.parent, owner);

    private static void ClearChild(GameObject child, Transform owner)
    {
        if (OwnsChild(child, owner))
        {
            child.SetActive(false);
            // Destroy is deferred. Detach so a second checkout cannot capture this child.
            child.transform.SetParent(null, worldPositionStays: false);
            Object.Destroy(child);
        }
    }

    private static MaterialPropertyBlock? TrimColor(Material trim)
    {
        if (!trim.HasProperty("_BaseColor"))
        {
            return null;
        }

        // The till tints the renderer from its cover color. Keep the PVC slot's own color.
        var color = new MaterialPropertyBlock();
        color.SetColor("_BaseColor", trim.GetColor("_BaseColor"));
        return color;
    }
}
