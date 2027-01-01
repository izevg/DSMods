using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Runtime.Resources.Buffers;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

[StructLayout(LayoutKind.Auto)]
internal readonly record struct CounterProductGeometry(
    CounterItemSpec Spec,
    Vector3 LocalCenter,
    Vector3 CachedScale = default,
    Product? Owner = null,
    ProductData? Data = null
)
{
    private static readonly List<Collider> ColliderScratch = new(4);

    internal CounterItemSpec Spec { get; } = Spec;

    private Vector3 LocalCenter { get; } = LocalCenter;

    internal Vector3 CachedScale { get; } = CachedScale;

    internal static CounterProductGeometry Read(CounterItem item)
    {
        Product product = item.product;
        if (product == null || !product.gameObject.activeInHierarchy || !Supports(product.Format))
        {
            return default;
        }

        Transform root = product.transform;
        Vector3 scale = root.lossyScale;
        if (
            !UniformPositive(root.localScale)
            || !UniformPositive(scale)
            || Measure(product) is not { } bounds
        )
        {
            return default;
        }

        Vector3 size = Vector3.Scale(bounds.size, scale);
        Vector3 center = Vector3.Scale(bounds.center, scale);
        return Finite(center) && Positive(size)
            ? new(Describe(product.Format, item.line, size), center, scale, product, product.data)
            : default;
    }

    internal bool IsValid =>
        Owner != null && Spec.Width > 0f && Spec.Depth > 0f && Spec.Height > 0f;

    internal bool SameGeometry(CounterProductGeometry previous) =>
        ReferenceEquals(Owner, previous.Owner)
        && ReferenceEquals(Data, previous.Data)
        && Spec.Kind == previous.Spec.Kind
        && Spec.CanStandOnEnd == previous.Spec.CanStandOnEnd
        && MathF.Abs(Spec.Width - previous.Spec.Width) <= 0.00001f
        && MathF.Abs(Spec.Depth - previous.Spec.Depth) <= 0.00001f
        && MathF.Abs(Spec.Height - previous.Spec.Height) <= 0.00001f
        && (LocalCenter - previous.LocalCenter).sqrMagnitude <= 0.0000000001f
        && CachedScale == previous.CachedScale;

    private static bool Supports(ProductFormat format) =>
        format
            is ProductFormat.Doujin
                or ProductFormat.Manga
                or ProductFormat.Magazine
                or ProductFormat.Dvd
                or ProductFormat.Game
                or ProductFormat.Figure
                or ProductFormat.FigureLoose
                or ProductFormat.DakimakuraPack
                or ProductFormat.Tapestry
                or ProductFormat.Goods
                or ProductFormat.TcgPack
                or ProductFormat.TcgBox
                or ProductFormat.TcgSingle;

    private static bool UniformPositive(Vector3 scale) =>
        Positive(scale)
        && MathF.Abs(scale.x - scale.y) <= scale.x * 0.001f
        && MathF.Abs(scale.x - scale.z) <= scale.x * 0.001f;

    private static bool Positive(Vector3 v) => Finite(v) && v.x > 0f && v.y > 0f && v.z > 0f;

    private static bool Finite(Vector3 v) =>
        float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    internal static CounterItemSpec Describe(ProductFormat format, int line, Vector3 size)
    {
        var roll = CounterItemSpec.RolledTapestry(line);
        return format switch
        {
            ProductFormat.DakimakuraPack
            or ProductFormat.Figure
            or ProductFormat.Game
            or ProductFormat.FigureLoose
            or ProductFormat.TcgBox => new(
                line,
                CounterItemKind.UprightBox,
                size.x,
                size.z,
                size.y,
                CanStandOnEnd: format == ProductFormat.TcgBox
            ),
            ProductFormat.Tapestry
                when Vector3.Distance(size, new(roll.Width, roll.Depth, roll.Height)) < 0.0001f =>
                roll,
            ProductFormat.Doujin or ProductFormat.Magazine => new(
                line,
                CounterItemKind.FlatBase,
                size.x,
                size.y,
                size.z
            ),
            _ => new(line, CounterItemKind.FlatStackable, size.x, size.y, size.z),
        };
    }

    internal (Vector3 Position, Quaternion Rotation) WorldPose(
        Register register,
        CounterPlacement placement
    )
    {
        Quaternion rotation =
            Quaternion.AngleAxis(placement.YawDeg, Vector3.up)
            * BaseRotation(register, placement.Upright, placement.OnEnd);
        Vector3 center = register.OnCounter(
            placement.CenterX,
            placement.CenterY,
            placement.BaseUp + placement.Height / 2f
        );
        return (center - rotation * LocalCenter, rotation);
    }

    internal CounterPlacement CurrentPlacement(
        Register register,
        CounterItem item,
        CounterPlacement fallback
    )
    {
        if (item.transform.position.y < register.TopY - 1f)
        {
            return fallback;
        }

        Vector3 position = item.transform.position;
        Quaternion rotation = item.transform.rotation;
        Vector3 worldCenter = position + rotation * LocalCenter;
        Vector3 delta = worldCenter - register.OnCounter(0f, 0f, 0f);
        float centerX = Vector3.Dot(delta, register.Right);
        float centerY = Vector3.Dot(delta, register.ToClerk);
        float baseUp = Mathf.Max(0f, delta.y - fallback.Height * 0.5f);
        Quaternion baseRot = BaseRotation(register, fallback.Upright, fallback.OnEnd);
        Vector3 forward = rotation * Quaternion.Inverse(baseRot) * Vector3.forward;
        float yawDeg = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        return CounterPlacement.FromPose(Spec, centerX, centerY, baseUp, yawDeg, fallback.OnEnd);
    }

    private static Quaternion BaseRotation(Register register, bool upright, bool onEnd)
    {
        Quaternion rotation =
            Quaternion.LookRotation(register.ToClerk, Vector3.up)
            * (upright ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.Euler(90f, 0f, 0f));
        if (onEnd)
        {
            rotation *= Quaternion.Euler(0f, 0f, 90f);
        }

        return rotation;
    }

    private static Bounds? Measure(Product product)
    {
        Bounds? result = null;
        Matrix4x4 toProduct = product.transform.worldToLocalMatrix;
        IncludeVisualBounds(product, toProduct, ref result);

        ColliderScratch.Clear();
        product.GetComponentsInChildren(includeInactive: false, ColliderScratch);
        foreach (Collider collider in ColliderScratch)
        {
            if (collider == null || !collider.enabled || collider.isTrigger)
            {
                continue;
            }

            if (MeasureSolid(collider, toProduct) is not { } solid)
            {
                return null;
            }

            Include(ref result, solid);
        }

        return result;
    }

    private static void IncludeVisualBounds(
        Product product,
        Matrix4x4 toProduct,
        ref Bounds? result
    )
    {
        List<Renderer> renderers = RendererBufferPool.RentList();
        try
        {
            product.GetComponentsInChildren(includeInactive: false, renderers);
            foreach (Renderer renderer in renderers)
            {
                if (
                    renderer != null
                    && renderer.enabled
                    && renderer is MeshRenderer or SkinnedMeshRenderer
                )
                {
                    Bounds visual = CounterBoundsProjection.TransformBounds(
                        renderer.localBounds,
                        toProduct * renderer.localToWorldMatrix
                    );
                    Include(ref result, visual);
                }
            }
        }
        finally
        {
            RendererBufferPool.ReturnList(renderers);
        }
    }

    private static Bounds? MeasureSolid(Collider collider, Matrix4x4 toProduct)
    {
        Bounds measured = collider switch
        {
            BoxCollider box => CounterBoundsProjection.TransformBounds(
                new Bounds(box.center, box.size),
                toProduct * box.transform.localToWorldMatrix
            ),
            MeshCollider mesh when mesh.sharedMesh != null =>
                CounterBoundsProjection.TransformBounds(
                    mesh.sharedMesh.bounds,
                    toProduct * mesh.transform.localToWorldMatrix
                ),
            _ => CounterBoundsProjection.TransformBounds(collider.bounds, toProduct),
        };
        return Positive(measured.size) && Finite(measured.center) ? measured : null;
    }

    private static void Include(ref Bounds? result, Bounds bounds)
    {
        if (!Finite(bounds.center) || !Positive(bounds.size))
        {
            return;
        }

        if (result is { } combined)
        {
            combined.Encapsulate(bounds);
            result = combined;
        }
        else
        {
            result = bounds;
        }
    }
}
