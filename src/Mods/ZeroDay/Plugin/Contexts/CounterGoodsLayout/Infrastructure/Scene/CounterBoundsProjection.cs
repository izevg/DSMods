using System;
using System.Collections.Generic;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class CounterBoundsProjection
{
    internal static CounterBox3D ProjectLocalBounds(
        Bounds localBounds,
        Matrix4x4 localToWorld,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk
    )
    {
        Vector3 worldCenter = localToWorld.MultiplyPoint3x4(localBounds.center);
        var (ex, ey, ez) = TransformAxes(localBounds.extents, localToWorld);
        return ProjectBasis(worldCenter, ex, ey, ez, origin, right, clerk);
    }

    internal static CounterBox3D ProjectWorldBounds(
        Bounds worldBounds,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk
    )
    {
        Vector3 ext = worldBounds.extents;
        return ProjectBasis(
            worldBounds.center,
            new Vector3(ext.x, 0f, 0f),
            new Vector3(0f, ext.y, 0f),
            new Vector3(0f, 0f, ext.z),
            origin,
            right,
            clerk
        );
    }

    private static CounterBox3D ProjectBasis(
        Vector3 worldCenter,
        Vector3 ex,
        Vector3 ey,
        Vector3 ez,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk
    )
    {
        Vector3 delta = worldCenter - origin;
        float cx = Vector3.Dot(delta, right);
        float cy = Vector3.Dot(delta, clerk);
        float cu = delta.y;
        float rx =
            Mathf.Abs(Vector3.Dot(ex, right))
            + Mathf.Abs(Vector3.Dot(ey, right))
            + Mathf.Abs(Vector3.Dot(ez, right));
        float ry =
            Mathf.Abs(Vector3.Dot(ex, clerk))
            + Mathf.Abs(Vector3.Dot(ey, clerk))
            + Mathf.Abs(Vector3.Dot(ez, clerk));
        float ru = Mathf.Abs(ex.y) + Mathf.Abs(ey.y) + Mathf.Abs(ez.y);
        return new CounterBox3D(cx - rx, cx + rx, cy - ry, cy + ry, cu - ru, cu + ru);
    }

    internal static CounterBox3D ProjectColliderBounds(
        Collider collider,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk
    )
    {
        if (collider is BoxCollider box)
        {
            return ProjectLocalBounds(
                new Bounds(box.center, box.size),
                collider.transform.localToWorldMatrix,
                origin,
                right,
                clerk
            );
        }

        if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null)
        {
            return ProjectLocalBounds(
                meshCollider.sharedMesh.bounds,
                collider.transform.localToWorldMatrix,
                origin,
                right,
                clerk
            );
        }

        return ProjectWorldBounds(collider.bounds, origin, right, clerk);
    }

    internal static Bounds TransformBounds(Bounds bounds, Matrix4x4 transform)
    {
        var (ex, ey, ez) = TransformAxes(bounds.extents, transform);
        Vector3 span = Abs(ex) + Abs(ey) + Abs(ez);
        return new Bounds(transform.MultiplyPoint3x4(bounds.center), span * 2f);
    }

    private static (Vector3 X, Vector3 Y, Vector3 Z) TransformAxes(
        Vector3 extents,
        Matrix4x4 transform
    ) =>
        (
            transform.MultiplyVector(Vector3.right * extents.x),
            transform.MultiplyVector(Vector3.up * extents.y),
            transform.MultiplyVector(Vector3.forward * extents.z)
        );

    private static Vector3 Abs(Vector3 value) =>
        new(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
}
