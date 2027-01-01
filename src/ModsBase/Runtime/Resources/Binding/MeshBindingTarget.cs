using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Binding;

public sealed class MeshBindingTarget(
    MeshFilter filter,
    Renderer renderer,
    IReadOnlyList<Material> materials
)
{
    private Mesh? _installed;
    private Frame? _restore;

    public LODGroup? LodGroup { get; set; }

    public IReadOnlyList<LOD>? LodSlots { get; set; }

    public BoxCollider? Collider { get; set; }

    public IReadOnlyList<MaterialPropertyBlock?>? PropertyBlocks { get; set; }

    // The caller owns the renderer's entire lifetime and is its only property-block writer.
    public bool OwnsRendererPropertyBlocks { get; init; }

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The returned release callback owns the matching mesh's restoration."
    )]
    internal Action Apply(Mesh mesh, TeardownScope rollback)
    {
        var replacement = new Frame(this);
        if (_installed != null && !ReferenceEquals(replacement.Mesh, _installed))
        {
            throw new InvalidOperationException("The mesh filter changed ownership.");
        }

        var next = materials.ToArray();
        LOD[]? installedLods = LodSlots?.ToArray();
        if (
            next.Length != mesh.subMeshCount
            || (PropertyBlocks is { } blocks && blocks.Count != next.Length)
        )
        {
            throw new InvalidOperationException(
                "Material and property block slots must match the staged mesh."
            );
        }

        bool[] clearedSlots = new bool[next.Length];
        for (int slot = 0; slot < next.Length; slot++)
        {
            clearedSlots[slot] = PropertyBlocks?[slot]?.isEmpty != false;
        }
        if (!OwnsRendererPropertyBlocks && Array.IndexOf(clearedSlots, false) >= 0)
        {
            throw new InvalidOperationException(
                "Opaque property blocks require a dedicated renderer."
            );
        }

        rollback.Register(replacement.Restore);
        replacement.Apply(mesh, next, PropertyBlocks, installedLods);
        Frame baseline = _restore ?? replacement;
        _restore = baseline;
        _installed = mesh;
        return () => Release(mesh, baseline, next, installedLods, clearedSlots);
    }

    private void Release(
        Mesh mesh,
        Frame baseline,
        Material[] installed,
        LOD[]? installedLods,
        bool[] clearedSlots
    )
    {
        if (!ReferenceEquals(_installed, mesh))
        {
            return;
        }

        _installed = null;
        _restore = null;
        baseline.RestoreIfOwned(mesh, installed, installedLods, clearedSlots);
    }

    private sealed class Frame
    {
        private readonly MeshBindingTarget _target;
        private readonly Material[] _materials;
        private readonly MaterialPropertyBlock[] _blocks;
        private readonly LODGroup? _group;
        private readonly LOD[]? _lods;
        private readonly BoxCollider? _collider;
        private readonly Vector3 _center;
        private readonly Vector3 _size;

        internal Mesh? Mesh { get; }

        internal Frame(MeshBindingTarget target)
        {
            _target = target;
            Mesh = target.Filter.sharedMesh;
            _materials = target.Renderer.sharedMaterials;
            _blocks = new MaterialPropertyBlock[_materials.Length];
            for (int slot = 0; slot < _blocks.Length; slot++)
            {
                var block = new MaterialPropertyBlock();
                target.Renderer.GetPropertyBlock(block, slot);
                _blocks[slot] = block;
            }
            _group = target.LodGroup;
            _lods = _group != null ? _group.GetLODs() : null;
            _collider = target.Collider;
            if (_collider != null)
            {
                _center = _collider.center;
                _size = _collider.size;
            }
        }

        internal void Apply(
            Mesh mesh,
            Material[] installed,
            IReadOnlyList<MaterialPropertyBlock?>? blocks,
            LOD[]? lods
        )
        {
            _target.Filter.sharedMesh = mesh;
            _target.Renderer.sharedMaterials = installed;
            for (int slot = 0; slot < installed.Length; slot++)
            {
                _target.Renderer.SetPropertyBlock(blocks?[slot], slot);
            }

            if (_group != null && lods is not null)
            {
                _group.SetLODs(lods);
            }

            if (_collider != null)
            {
                _collider.center = mesh.bounds.center;
                _collider.size = mesh.bounds.size;
            }
        }

        internal void RestoreIfOwned(
            Mesh mesh,
            Material[] installed,
            LOD[]? installedLods,
            bool[] clearedSlots
        )
        {
            if (_target.Filter != null && ReferenceEquals(_target.Filter.sharedMesh, mesh))
            {
                _target.Filter.sharedMesh = Mesh;
            }

            if (_target.Renderer != null && Matches(_target.Renderer.sharedMaterials, installed))
            {
                RestoreOwnedMaterialSlots(clearedSlots);
            }

            if (
                _collider != null
                && _collider.center.Equals(mesh.bounds.center)
                && _collider.size.Equals(mesh.bounds.size)
            )
            {
                RestoreCollider();
            }

            if (
                _group != null
                && _lods is not null
                && installedLods is not null
                && Matches(_group.GetLODs(), installedLods)
            )
            {
                _group.SetLODs(_lods);
            }
        }

        private void RestoreOwnedMaterialSlots(bool[] clearedSlots)
        {
            Renderer renderer = _target.Renderer;
            renderer.sharedMaterials = _materials;
            for (int slot = 0; slot < Math.Min(_blocks.Length, clearedSlots.Length); slot++)
            {
                if (
                    _target.OwnsRendererPropertyBlocks
                    || (clearedSlots[slot] && IsSlotEmpty(renderer, slot))
                )
                {
                    MaterialPropertyBlock block = _blocks[slot];
                    renderer.SetPropertyBlock(block.isEmpty ? null : block, slot);
                }
            }
        }

        private static bool IsSlotEmpty(Renderer renderer, int slot)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block, slot);
            return block.isEmpty;
        }

        internal void Restore()
        {
            using var cleanup = new TeardownScope();
            if (_target.Filter != null)
            {
                cleanup.Register(() => _target.Filter.sharedMesh = Mesh);
            }
            if (_target.Renderer != null)
            {
                cleanup.Register(RestoreMaterials);
            }
            if (_group != null && _lods is not null)
            {
                cleanup.Register(() => _group.SetLODs(_lods));
            }
            cleanup.Register(RestoreCollider);
        }

        private void RestoreMaterials()
        {
            _target.Renderer.sharedMaterials = _materials;
            for (int slot = 0; slot < _blocks.Length; slot++)
            {
                MaterialPropertyBlock block = _blocks[slot];
                _target.Renderer.SetPropertyBlock(block.isEmpty ? null : block, slot);
            }
        }

        private void RestoreCollider()
        {
            if (_collider != null)
            {
                _collider.size = _size;
                _collider.center = _center;
            }
        }

        private static bool Matches(Material[] actual, Material[] expected) =>
            actual.Length == expected.Length
            && actual
                .Zip(expected, static (left, right) => ReferenceEquals(left, right))
                .All(static match => match);

        private static bool Matches(LOD[] actual, IReadOnlyList<LOD> expected) =>
            actual.Length == expected.Count
            && actual.Zip(expected, SameLod).All(static match => match);

        private static bool SameLod(LOD a, LOD b) =>
            a.screenRelativeTransitionHeight.Equals(b.screenRelativeTransitionHeight)
            && a.fadeTransitionWidth.Equals(b.fadeTransitionWidth)
            && a.renderers.Length == b.renderers.Length
            && a.renderers.Zip(b.renderers, static (left, right) => ReferenceEquals(left, right))
                .All(static match => match);
    }

    private MeshFilter Filter => filter;

    private Renderer Renderer => renderer;
}
