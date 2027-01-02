using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using static DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterBoundsProjection;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static partial class CounterSceneReader
{
    private const float MinObstacleTopUp = -0.002f;

    private const float MaxObstacleBottomUp = 1.20f;

    private static readonly Stack<Transform> WalkStack = new(64);

    private static readonly Stack<Transform> RackStockStack = new(32);

    private static readonly List<Collider> ColliderScratch = new(8);

    private static readonly Dictionary<Transform, CounterPropObstacle> MergedObstacles = new(32);

    private static readonly List<CounterPropObstacle> ObstacleListScratch = new(32);

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct PropInput(
        Bounds Bounds,
        Matrix4x4 Matrix,
        bool WorldSpace,
        Mesh? Mesh
    );

    private sealed class PropProjection
    {
        internal PropInput Input;
        internal (Vector3 Origin, Vector3 Right, Vector3 Clerk) Basis;
        internal CounterBox3D Box;
        internal int Observation;
    }

    private static void CollectObstaclesRecursive(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Transform root,
        CounterZoneBounds expandedTabletop,
        bool includeRoot
    )
    {
        WalkStack.Clear();
        WalkStack.Push(root);
        while (WalkStack.Count > 0)
        {
            Transform current = WalkStack.Pop();
            if (!current.gameObject.activeInHierarchy || IsExcludedSubtree(current))
            {
                continue;
            }

            if (current == root ? includeRoot : !IsSurfacePart(current.name))
            {
                string label = ResolvePropLabel(current, root);
                CollectTransformComponents(
                    cache,
                    inputs,
                    current,
                    current,
                    label,
                    expandedTabletop
                );
                if (current != root && current.TryGetComponent<ShelfSlot>(out ShelfSlot slot))
                {
                    CollectRackSlotMerchandise(cache, inputs, current, slot, expandedTabletop);
                }
            }

            for (int i = current.childCount - 1; i >= 0; i--)
            {
                WalkStack.Push(current.GetChild(i));
            }
        }
    }

    private static string ResolvePropLabel(Transform current, Transform root)
    {
        Transform? cursor = current.parent;
        while (cursor != null && cursor != root)
        {
            if (cursor.name.Contains("BagStand", StringComparison.OrdinalIgnoreCase))
            {
                return $"{cursor.name}/{current.name}";
            }

            cursor = cursor.parent;
        }

        return current.name;
    }

    private static void CollectRackSlotMerchandise(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Transform slotTransform,
        ShelfSlot slot,
        CounterZoneBounds expandedTabletop
    )
    {
        string label = $"RackStock/{slotTransform.name}";
        RackStockStack.Clear();
        for (int i = slotTransform.childCount - 1; i >= 0; i--)
        {
            RackStockStack.Push(slotTransform.GetChild(i));
        }

        if (slot.ownStock != null && !slot.ownStock.IsChildOf(slotTransform))
        {
            RackStockStack.Push(slot.ownStock);
        }

        while (RackStockStack.Count > 0)
        {
            Transform item = RackStockStack.Pop();
            if (!item.gameObject.activeInHierarchy || item.TryGetComponent<CounterItem>(out _))
            {
                continue;
            }

            CollectTransformComponents(cache, inputs, slotTransform, item, label, expandedTabletop);
            for (int i = item.childCount - 1; i >= 0; i--)
            {
                RackStockStack.Push(item.GetChild(i));
            }
        }
    }

    private static void CollectTransformComponents(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Transform obstacleOwner,
        Transform current,
        string label,
        CounterZoneBounds expandedTabletop
    )
    {
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            current.GetComponents(renderers);
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                if (
                    renderer != null
                    && renderer.enabled
                    && renderer is MeshRenderer or SkinnedMeshRenderer
                )
                {
                    var input = new PropInput(
                        renderer.localBounds,
                        current.localToWorldMatrix,
                        false,
                        null
                    );
                    CounterBox3D box = ProjectProp(cache, inputs, renderer, input);
                    TryRecordObstacle(obstacleOwner, label, box, expandedTabletop);
                }
            }
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }

        ColliderScratch.Clear();
        current.GetComponents(ColliderScratch);
        for (int i = 0; i < ColliderScratch.Count; i++)
        {
            Collider collider = ColliderScratch[i];
            if (collider == null || !collider.enabled || collider.isTrigger)
            {
                continue;
            }

            PropInput input = collider switch
            {
                BoxCollider box => new(
                    new Bounds(box.center, box.size),
                    current.localToWorldMatrix,
                    false,
                    null
                ),
                MeshCollider mesh when mesh.sharedMesh is { } shape && shape != null => new(
                    shape.bounds,
                    current.localToWorldMatrix,
                    false,
                    shape
                ),
                _ => new(collider.bounds, default, true, null),
            };
            CounterBox3D projected = ProjectProp(cache, inputs, collider, input);
            TryRecordObstacle(obstacleOwner, label, projected, expandedTabletop);
        }
    }

    private static CounterBox3D ProjectProp(
        SurfaceCache cache,
        SurfaceInputs inputs,
        Component part,
        PropInput input
    )
    {
        var basis = (inputs.Origin, inputs.Right, inputs.Clerk);
        if (!cache.Projections.TryGetValue(part, out PropProjection projection))
        {
            projection = new PropProjection();
            cache.Projections.Add(part, projection);
        }

        if (
            projection.Observation == 0
            || !input.Equals(projection.Input)
            || !basis.Equals(projection.Basis)
        )
        {
            projection.Input = input;
            projection.Basis = basis;
            projection.Box = input.WorldSpace
                ? ProjectWorldBounds(input.Bounds, inputs.Origin, inputs.Right, inputs.Clerk)
                : ProjectLocalBounds(
                    input.Bounds,
                    input.Matrix,
                    inputs.Origin,
                    inputs.Right,
                    inputs.Clerk
                );
        }

        projection.Observation = cache.Observation;
        return projection.Box;
    }

    private static void TryRecordObstacle(
        Transform owner,
        string name,
        CounterBox3D box,
        CounterZoneBounds expandedTabletop
    )
    {
        if (box.MaxUp <= MinObstacleTopUp || box.MinUp >= MaxObstacleBottomUp)
        {
            return;
        }

        float width = box.MaxX - box.MinX;
        float depth = box.MaxY - box.MinY;
        if (width <= 1e-4f || depth <= 1e-4f)
        {
            return;
        }

        // Skip any secondary flat slab collider spanning the whole counter body.
        if (width > 1.20f && depth > 0.45f && box.MaxUp <= 0.01f)
        {
            return;
        }

        var foot = new CounterZoneBounds(box.MinX, box.MaxX, box.MinY, box.MaxY);
        if (!expandedTabletop.Intersects(foot, 0f))
        {
            return;
        }

        var entry = new CounterPropObstacle(
            name,
            box.MinX,
            box.MaxX,
            box.MinY,
            box.MaxY,
            box.MinUp,
            box.MaxUp
        );
        if (MergedObstacles.TryGetValue(owner, out CounterPropObstacle existing))
        {
            MergedObstacles[owner] = new CounterPropObstacle(
                name,
                Mathf.Min(existing.MinX, entry.MinX),
                Mathf.Max(existing.MaxX, entry.MaxX),
                Mathf.Min(existing.MinY, entry.MinY),
                Mathf.Max(existing.MaxY, entry.MaxY),
                Mathf.Min(existing.MinUp, entry.MinUp),
                Mathf.Max(existing.MaxUp, entry.MaxUp)
            );
        }
        else
        {
            MergedObstacles.Add(owner, entry);
        }
    }

    private static bool IsExcludedSubtree(Transform current)
    {
        if (
            current.TryGetComponent<Product>(out _)
            || current.TryGetComponent<CounterItem>(out _)
            || current.TryGetComponent<GameSpawned>(out _)
        )
        {
            return true;
        }

        if (current.name.Contains("SneezeGuard", StringComparison.Ordinal))
        {
            return !HasAnyEnabledRenderer(current);
        }

        return false;
    }

    private static bool HasAnyEnabledRenderer(Transform root)
    {
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            root.GetComponentsInChildren(includeInactive: false, renderers);
            for (int i = 0; i < renderers.Count; i++)
            {
                if (renderers[i].enabled)
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }
    }

    private static bool IsSurfacePart(string name) =>
        IsBodyName(name)
        || name.Contains("CounterMat", StringComparison.Ordinal)
        || string.Equals(name, "counter_mat", StringComparison.Ordinal);
}
