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
    private const float BodyBevelInsetMeters = 0.012f;

    private const float TabletopExpandMargin = 0.06f;

    internal static CounterSurface? Read(Register register)
    {
        if (register.mat == null || register.mat.transform.parent == null)
        {
            return null;
        }

        return MeasureUnit(register, register.mat.transform.parent);
    }

    private static CounterSurface? MeasureUnit(Register register, Transform unit)
    {
        Vector3 origin = register.OnCounter(0f, 0f, 0f);
        Vector3 right = register.Right;
        Vector3 clerk = register.ToClerk;
        if (MeasureTabletopSupport(unit, origin, right, clerk) is not { } support)
        {
            return null;
        }

        CounterZoneBounds expanded = new(
            support.MinX - TabletopExpandMargin,
            support.MaxX + TabletopExpandMargin,
            support.MinY - TabletopExpandMargin,
            support.MaxY + TabletopExpandMargin
        );

        MergedObstacles.Clear();
        CollectObstaclesRecursive(unit, origin, right, clerk, expanded, includeRoot: false);
        if (register.BagStand != null && !register.BagStand.transform.IsChildOf(unit))
        {
            CollectObstaclesRecursive(
                register.BagStand.transform,
                origin,
                right,
                clerk,
                expanded,
                includeRoot: true
            );
        }

        ObstacleListScratch.Clear();
        foreach (KeyValuePair<Transform, CounterPropObstacle> pair in MergedObstacles)
        {
            ObstacleListScratch.Add(pair.Value);
        }

        RegisterLayout layout = RegisterLayout.Current ?? RegisterLayout.CounterView;
        return new CounterSurface(
            support,
            ObstacleListScratch,
            CounterSurface.DefaultLateralClearanceMeters,
            CounterSurface.DefaultVerticalClearanceMeters,
            goodsAnchor: (layout.goods.x, layout.goods.y),
            baggingAnchor: (layout.bagging.x, layout.bagging.y),
            useSoftAnchors: true
        );
    }

    private static CounterZoneBounds? MeasureTabletopSupport(
        Transform unit,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk
    )
    {
        CounterZoneBounds? support = null;
        float largest = 0f;
        WalkStack.Clear();
        WalkStack.Push(unit);
        while (WalkStack.Count > 0)
        {
            Transform candidate = WalkStack.Pop();
            if (!candidate.gameObject.activeInHierarchy || IsExcludedSubtree(candidate))
            {
                continue;
            }

            if (TrySupport(candidate, origin, right, clerk, largest) is { } top)
            {
                float area = (top.MaxX - top.MinX) * (top.MaxY - top.MinY);
                if (
                    area > largest
                    && top.MinX < 0f
                    && top.MaxX > 0f
                    && top.MinY < 0f
                    && top.MaxY > 0f
                )
                {
                    support = top;
                    largest = area;
                }
            }

            for (int i = 0; i < candidate.childCount; i++)
            {
                WalkStack.Push(candidate.GetChild(i));
            }
        }

        return support;
    }

    private static CounterZoneBounds? TrySupport(
        Transform body,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        float largest
    )
    {
        Mesh? mesh = body.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        CounterBox3D outer;
        if (mesh != null)
        {
            Matrix4x4 localToWorld = body.localToWorldMatrix;
            outer = ProjectLocalBounds(mesh.bounds, localToWorld, origin, right, clerk);
            if (
                mesh.isReadable
                && MayContainTabletop(outer, largest)
                && TryMeasureReadableFlatTop(mesh, localToWorld, origin, right, clerk, out var flat)
            )
            {
                return InsetBounds(flat, CounterSurface.DefaultEdgeInsetMeters);
            }
        }
        else if (!TryMeasureBodyOuterBox(body, origin, right, clerk, out outer))
        {
            return null;
        }

        if (
            outer.MaxUp is >= -0.03f and <= 0.02f
            && outer.MaxX - outer.MinX >= 0.3f
            && outer.MaxY - outer.MinY >= 0.2f
        )
        {
            float inset = BodyBevelInsetMeters + CounterSurface.DefaultEdgeInsetMeters;
            return InsetBounds(new(outer.MinX, outer.MaxX, outer.MinY, outer.MaxY), inset);
        }

        return null;
    }

    private static bool MayContainTabletop(CounterBox3D outer, float largest)
    {
        // A winning top spans the register origin and fits inside its projected mesh bounds.
        // Include slack for the separate vertex projection at the edges.
        const float pad = 0.0001f;
        float width = outer.MaxX - outer.MinX + 2f * pad;
        float depth = outer.MaxY - outer.MinY + 2f * pad;
        return outer.MinX <= pad
            && outer.MaxX >= -pad
            && outer.MinY <= pad
            && outer.MaxY >= -pad
            && outer.MinUp <= 0.02f + pad
            && outer.MaxUp >= -0.03f - pad
            && width >= 0.3f
            && depth >= 0.2f
            && width * depth > largest;
    }

    private static bool TryMeasureReadableFlatTop(
        Mesh mesh,
        Matrix4x4 localToWorld,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        out CounterZoneBounds bounds
    )
    {
        bounds = default;
        Vector3[] vertices = mesh.vertices;
        Vector3[] normals = mesh.normals;
        if (vertices.Length == 0 || normals.Length != vertices.Length)
        {
            return false;
        }

        float topH = FindFlatTopHeight(vertices, normals, localToWorld, origin);
        return !float.IsNegativeInfinity(topH)
            && TryAccumulateFlatTopBounds(
                vertices,
                normals,
                localToWorld,
                origin,
                right,
                clerk,
                topH,
                out bounds
            );
    }

    private static bool TryAccumulateFlatTopBounds(
        Vector3[] vertices,
        Vector3[] normals,
        Matrix4x4 ltw,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        float topH,
        out CounterZoneBounds bounds
    )
    {
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        var heightAxis = new Vector3(ltw.m10, ltw.m11, ltw.m12);
        int count = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 vertex = vertices[i];
            float h = Vector3.Dot(heightAxis, vertex) + ltw.m13 - origin.y;
            if (Mathf.Abs(h - topH) > 0.005f || ltw.MultiplyVector(normals[i]).normalized.y < 0.95f)
            {
                continue;
            }

            Vector3 delta = ltw.MultiplyPoint3x4(vertex) - origin;
            float x = Vector3.Dot(delta, right);
            float y = Vector3.Dot(delta, clerk);
            if (x < minX)
                minX = x;
            if (x > maxX)
                maxX = x;
            if (y < minY)
                minY = y;
            if (y > maxY)
                maxY = y;
            count++;
        }

        bounds = new CounterZoneBounds(minX, maxX, minY, maxY);
        return count >= 4 && maxX - minX >= 0.3f && maxY - minY >= 0.2f;
    }

    private static float FindFlatTopHeight(
        Vector3[] vertices,
        Vector3[] normals,
        Matrix4x4 ltw,
        Vector3 origin
    )
    {
        var heightAxis = new Vector3(ltw.m10, ltw.m11, ltw.m12);
        float bestH = float.NegativeInfinity;
        for (int i = 0; i < vertices.Length; i++)
        {
            float h = Vector3.Dot(heightAxis, vertices[i]) + ltw.m13 - origin.y;
            if (
                h is >= -0.03f and <= 0.02f
                && h > bestH
                && !(ltw.MultiplyVector(normals[i]).normalized.y < 0.95f)
            )
            {
                bestH = h;
            }
        }

        return bestH;
    }

    private static bool TryMeasureBodyOuterBox(
        Transform body,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        out CounterBox3D box
    )
    {
        if (body.TryGetComponent(out Renderer renderer) && renderer.enabled)
        {
            box = ProjectLocalBounds(
                renderer.localBounds,
                body.localToWorldMatrix,
                origin,
                right,
                clerk
            );
            return true;
        }

        if (body.TryGetComponent(out Collider collider) && collider.enabled && !collider.isTrigger)
        {
            box = ProjectColliderBounds(collider, origin, right, clerk);
            return true;
        }

        box = default;
        return false;
    }

    private static bool IsBodyName(string name) =>
        name.EndsWith("_Body", StringComparison.Ordinal)
        || string.Equals(name, "Body", StringComparison.Ordinal);

    private static CounterZoneBounds InsetBounds(CounterZoneBounds bounds, float inset)
    {
        float minX = bounds.MinX + inset;
        float maxX = bounds.MaxX - inset;
        float minY = bounds.MinY + inset;
        float maxY = bounds.MaxY - inset;
        return minX < maxX && minY < maxY ? new CounterZoneBounds(minX, maxX, minY, maxY) : bounds;
    }
}
