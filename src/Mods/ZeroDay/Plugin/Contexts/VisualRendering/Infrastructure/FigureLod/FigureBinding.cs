using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using Hshop;
using Hshop.Game;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal sealed class FigureBinding(ShelfItem shelf, MeshFilter filter, MeshRenderer renderer)
{
    private readonly List<Material> _materials = [];
    private Material[]? _authoredMaterials;
    private int[]? _materialStamps;
    private Mesh? _installed;
    private ILease? _meshLease;
    private MeshFilter? _proxyFilter;
    private Mesh? _shadowMesh;
    private MeshRenderer? _proxy;
    private ShadowCastingMode? _originalShadow;
    private bool _reduced;

    internal ShelfItem Shelf { get; } = shelf;
    internal MeshFilter Filter { get; } = filter;
    internal MeshRenderer Renderer { get; } = renderer;
    internal Mesh Original { get; } = filter.sharedMesh;
    internal Product Product { get; } = shelf.product;
    private ProductData Data { get; } = shelf.product.data;
    internal int Variant { get; } = shelf.product.Variant;
    internal int LastSeen { get; set; }
    internal bool MaterialsLengthChanged { get; private set; }

    internal bool Eligible()
    {
        if (
            Shelf == null
            || Product == null
            || Filter == null
            || Renderer == null
            || Original == null
            || !Shelf.isActiveAndEnabled
            || !Product.isActiveAndEnabled
            || Shelf.product != Product
            || Shelf.slot == null
            || Shelf.slot == StockBatcher.pinned
            || Shelf.transform != Product.transform
            || Shelf.transform.parent != Shelf.slot.transform
            || Product.data != Data
            || Filter.transform.parent != Product.transform
            || Product.Variant != Variant
            || Filter.sharedMesh != Original
            || Renderer.forceRenderingOff
            || Renderer.isPartOfStaticBatch
            || !Renderer.enabled
            || Product.Wrapped
        )
        {
            return false;
        }

        if (Product.TryGetComponent(out Carryable carry) && carry.IsHeld)
        {
            return false;
        }

        return MaterialsMatch();
    }

    private bool MaterialsMatch()
    {
        Renderer.GetSharedMaterials(_materials);
        if (_authoredMaterials is not null && _authoredMaterials.Length != _materials.Count)
        {
            MaterialsLengthChanged = true;
            return false;
        }

        if (_materials.Count != Original.subMeshCount || Renderer.HasPropertyBlock())
        {
            return false;
        }

        for (int i = 0; i < _materials.Count; i++)
        {
            Material material = _materials[i];
            if (
                !OpaqueShadowCaster(material)
                || (
                    _authoredMaterials is not null
                    && (
                        _authoredMaterials[i] != material
                        || _materialStamps![i] != material.ComputeCRC()
                    )
                )
            )
            {
                return false;
            }
        }

        if (_authoredMaterials is null)
        {
            _authoredMaterials = _materials.ToArray();
            _materialStamps = new int[_authoredMaterials.Length];
            for (int i = 0; i < _materialStamps.Length; i++)
            {
                _materialStamps[i] = _authoredMaterials[i].ComputeCRC();
            }
        }

        return true;
    }

    private static bool OpaqueShadowCaster(Material? material)
    {
        if (
            material == null
            || material.shader == null
            || material.renderQueue > (int)RenderQueue.GeometryLast
            || material.FindPass("ShadowCaster") < 0
            || !material.GetShaderPassEnabled("ShadowCaster")
            || material.IsKeywordEnabled("_ALPHATEST_ON")
            || material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")
            || (material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > 0f)
            || (material.HasProperty("_Surface") && material.GetFloat("_Surface") != 0f)
        )
        {
            return false;
        }

        return material.shader.name is "Universal Render Pipeline/Lit" or "Hshop/LitAA";
    }

    internal bool Reduced(Camera camera)
    {
        Bounds bounds = Renderer.bounds;
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                (i & 1) == 0 ? min.x : max.x,
                (i & 2) == 0 ? min.y : max.y,
                (i & 4) == 0 ? min.z : max.z
            );
            Vector3 projected = camera.WorldToViewportPoint(corner);
            if (projected.z <= camera.nearClipPlane)
            {
                _reduced = false;
                return false;
            }

            low = Mathf.Min(low, projected.y);
            high = Mathf.Max(high, projected.y);
        }

        float distance = Mathf.Sqrt(bounds.SqrDistance(camera.transform.position));
        _reduced = FigureLodPolicy.Reduce(_reduced, distance, high - low);
        return _reduced;
    }

    internal void Swap(Mesh? visual, Mesh? proxy, Material? shadow)
    {
        ShadowCastingMode authored = Renderer.shadowCastingMode;
        if (authored == ShadowCastingMode.On)
        {
            bool placed = proxy != null && shadow != null && PlaceProxy(proxy, shadow);
            if (!placed && visual != null)
            {
                placed = PlaceProxy(Original, null);
            }

            if (!placed)
            {
                return;
            }

            _originalShadow = authored;
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            _proxy!.enabled = true;
        }
        else if (authored != ShadowCastingMode.Off)
        {
            return;
        }

        if (visual != null && ShadowBudgetAdapter.TryAcquireSharedMesh(Filter, out ILease? lease))
        {
            _meshLease = lease;
            _installed = visual;
            Filter.sharedMesh = visual;
        }
    }

    private bool PlaceProxy(Mesh mesh, Material? shadow)
    {
        Transform source = Filter.transform;
        Vector3 pos = source.position;
        Quaternion rotation = source.rotation;
        Vector3 scale = source.lossyScale;
        Matrix4x4 matrix = source.localToWorldMatrix;
        Matrix4x4 candidate = Matrix4x4.TRS(pos, rotation, scale);
        for (int i = 0; i < 16; i++)
        {
            if (!float.IsFinite(matrix[i]) || MathF.Abs(matrix[i] - candidate[i]) > 0.00001f)
            {
                return false;
            }
        }

        if (_proxy == null)
        {
            var root = new GameObject("ZeroDay Figure Shadow Proxy")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            _proxyFilter = root.AddComponent<MeshFilter>();
            _proxy = root.AddComponent<MeshRenderer>();
            _proxy.enabled = false;
            _proxy.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            _proxy.receiveShadows = false;
        }

        if (_shadowMesh != mesh)
        {
            _shadowMesh = mesh;
            _proxyFilter!.sharedMesh = mesh;
            if (shadow != null)
            {
                _proxy.sharedMaterials = [shadow];
            }
            else
            {
                _proxy.sharedMaterials = _authoredMaterials;
            }
        }

        _proxy.gameObject.layer = Renderer.gameObject.layer;
        _proxy.renderingLayerMask = Renderer.renderingLayerMask;
        _proxy.transform.SetPositionAndRotation(pos, rotation);
        _proxy.transform.localScale = scale;
        return true;
    }

    internal void Restore()
    {
        if (_proxy != null)
        {
            _proxy.enabled = false;
        }

        if (!ReferenceEquals(_installed, null) && Filter != null && Filter.sharedMesh == _installed)
        {
            Filter.sharedMesh = Original;
        }

        if (
            _originalShadow is { } mode
            && Renderer != null
            && Renderer.shadowCastingMode == ShadowCastingMode.Off
        )
        {
            Renderer.shadowCastingMode = mode;
        }

        _installed = null;
        _originalShadow = null;
        _meshLease?.Dispose();
        _meshLease = null;
    }

    internal void Release()
    {
        Restore();
        if (_proxy != null)
        {
            UnityEngine.Object.Destroy(_proxy.gameObject);
            _proxy = null;
            _proxyFilter = null;
            _shadowMesh = null;
        }
    }
}
