using System;
using System.Collections.Generic;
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

    private static readonly List<Collider> ColliderScratch = new(8);

    private static readonly Dictionary<Transform, CounterPropObstacle> MergedObstacles = new(32);

    private static readonly List<CounterPropObstacle> ObstacleListScratch = new(32);

    private static void CollectObstaclesRecursive(
        Transform root,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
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
                CollectTransformComponents(current, label, origin, right, clerk, expandedTabletop);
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

    private static void CollectTransformComponents(
        Transform current,
        string label,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        CounterZoneBounds expandedTabletop
    )
    {
        CollectTransformRenderers(current, label, origin, right, clerk, expandedTabletop);
        ColliderScratch.Clear();
        current.GetComponents(ColliderScratch);
        for (int i = 0; i < ColliderScratch.Count; i++)
        {
            Collider collider = ColliderScratch[i];
            if (collider == null || !collider.enabled || collider.isTrigger)
            {
                continue;
            }

            CounterBox3D box = ProjectColliderBounds(collider, origin, right, clerk);
            TryRecordObstacle(current, label, box, expandedTabletop);
        }
    }

    private static void CollectTransformRenderers(
        Transform current,
        string label,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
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
                    CounterBox3D box = ProjectLocalBounds(
                        renderer.localBounds,
                        renderer.transform.localToWorldMatrix,
                        origin,
                        right,
                        clerk
                    );
                    TryRecordObstacle(current, label, box, expandedTabletop);
                }
            }
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }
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
