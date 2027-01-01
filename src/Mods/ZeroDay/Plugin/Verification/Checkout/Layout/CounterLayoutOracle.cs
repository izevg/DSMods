using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.Verification;

internal static partial class CounterGoodsLayoutChecks
{
    private static PropOracle BuildIndependentPropOracle(Register register)
    {
        VerificationAssert.That(
            register.mat != null && register.mat.transform.parent != null,
            "Register counter unit missing."
        );
        Transform unit = register.mat!.transform.parent!;
        Vector3 origin = register.OnCounter(0f, 0f, 0f);
        Vector3 right = register.Right;
        Vector3 clerk = register.ToClerk;
        CounterZoneBounds support = (
            CounterSceneReader.Read(register)
            ?? throw new InvalidOperationException("Register tabletop is unproved.")
        ).SupportBounds;
        CounterZoneBounds expanded = new(
            support.MinX - 0.06f,
            support.MaxX + 0.06f,
            support.MinY - 0.06f,
            support.MaxY + 0.06f
        );
        var props = new List<CounterPropObstacle>(32);
        CollectOracleProps(unit, origin, right, clerk, expanded, props);
        if (register.BagStand != null && !register.BagStand.transform.IsChildOf(unit))
        {
            CollectOracleProps(register.BagStand.transform, origin, right, clerk, expanded, props);
        }

        return new PropOracle(support, props);
    }

    private static void CollectOracleProps(
        Transform root,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        CounterZoneBounds expanded,
        List<CounterPropObstacle> target
    )
    {
        var stack = new Stack<Transform>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Transform current = stack.Pop();
            if (
                !current.gameObject.activeSelf
                || current.TryGetComponent<Product>(out _)
                || current.TryGetComponent<CounterItem>(out _)
                || current.TryGetComponent<GameSpawned>(out _)
            )
            {
                continue;
            }

            bool isGuard = current.name.Contains("SneezeGuard", StringComparison.Ordinal);
            if (isGuard && !current.GetComponentsInChildren<Renderer>().Any(static r => r.enabled))
            {
                continue;
            }

            bool isSurface =
                current.name.EndsWith("_Body", StringComparison.Ordinal)
                || string.Equals(current.name, "Body", StringComparison.Ordinal)
                || current.name.Contains("CounterMat", StringComparison.Ordinal)
                || string.Equals(current.name, "counter_mat", StringComparison.Ordinal);
            if (current != root && !isSurface)
            {
                string label = ResolveOracleLabel(current, root);
                RecordOracleComponents(current, label, origin, right, clerk, expanded, target);
            }

            for (int i = 0; i < current.childCount; i++)
            {
                stack.Push(current.GetChild(i));
            }
        }
    }

    private static string ResolveOracleLabel(Transform current, Transform root)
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

    private static void RecordOracleComponents(
        Transform current,
        string label,
        Vector3 origin,
        Vector3 right,
        Vector3 clerk,
        CounterZoneBounds expanded,
        List<CounterPropObstacle> target
    )
    {
        foreach (Renderer renderer in current.GetComponents<Renderer>())
        {
            if (renderer.enabled && renderer is MeshRenderer or SkinnedMeshRenderer)
            {
                CounterBox3D box = CounterBoundsProjection.ProjectLocalBounds(
                    renderer.localBounds,
                    renderer.transform.localToWorldMatrix,
                    origin,
                    right,
                    clerk
                );
                TryAppendOracleProp(label, box, expanded, target);
            }
        }

        foreach (Collider collider in current.GetComponents<Collider>())
        {
            if (!collider.enabled || collider.isTrigger)
            {
                continue;
            }

            CounterBox3D box = collider is BoxCollider b
                ? CounterBoundsProjection.ProjectLocalBounds(
                    new Bounds(b.center, b.size),
                    collider.transform.localToWorldMatrix,
                    origin,
                    right,
                    clerk
                )
                : CounterBoundsProjection.ProjectWorldBounds(collider.bounds, origin, right, clerk);
            TryAppendOracleProp(label, box, expanded, target);
        }
    }

    private static void TryAppendOracleProp(
        string name,
        CounterBox3D box,
        CounterZoneBounds expanded,
        List<CounterPropObstacle> target
    )
    {
        float w = box.MaxX - box.MinX;
        float d = box.MaxY - box.MinY;
        if (
            box.MaxUp <= -0.002f
            || box.MinUp >= 1.20f
            || w <= 1e-4f
            || d <= 1e-4f
            || (w > 1.20f && d > 0.45f && box.MaxUp <= 0.01f)
        )
        {
            return;
        }

        var foot = new CounterZoneBounds(box.MinX, box.MaxX, box.MinY, box.MaxY);
        if (!expanded.Intersects(foot, 0f))
        {
            return;
        }

        target.Add(
            new CounterPropObstacle(
                name,
                box.MinX,
                box.MaxX,
                box.MinY,
                box.MaxY,
                box.MinUp,
                box.MaxUp
            )
        );
    }

    private static void LogAndVerifyOracleFamilies(PropOracle oracle)
    {
        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout SupportInset x={oracle.Support.MinX:F4}..{oracle.Support.MaxX:F4}m y={oracle.Support.MinY:F4}..{oracle.Support.MaxY:F4}m props={oracle.Props.Count}"
            )
        );
        for (int i = 0; i < oracle.Props.Count; i++)
        {
            CounterPropObstacle p = oracle.Props[i];
            ModuleHost.Log?.LogInfo(
                FormattableString.Invariant(
                    $"[ModProbeDiag] CounterGoodsLayout Prop[{i}] {p.Name} x={p.MinX:F4}..{p.MaxX:F4} y={p.MinY:F4}..{p.MaxY:F4} h={p.MinUp:F4}..{p.MaxUp:F4}"
                )
            );
        }

        for (int i = 0; i < RequiredPropFamilies.Length; i++)
        {
            string family = RequiredPropFamilies[i];
            bool found = oracle.Props.Any(p =>
                p.Name.Contains(family, StringComparison.OrdinalIgnoreCase)
            );
            VerificationAssert.That(
                found,
                $"Independent prop oracle failed to discover required prop family '{family}'."
            );
        }
    }

    private static (CounterItem Item, CounterBox3D Box)[] SampleActiveItemBoxes(Register register)
    {
        var active = new List<(CounterItem, CounterBox3D)>(register.items.Count);
        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem item = register.items[i];
            if (
                item != null
                && item.gameObject.activeInHierarchy
                && item.transform.position.y >= register.TopY - 1f
            )
            {
                active.Add((item, ProjectProductBox(register, item.gameObject)));
            }
        }

        return active.ToArray();
    }

    private static CounterBox3D ProjectProductBox(Register register, GameObject item)
    {
        Vector3 origin = register.OnCounter(0f, 0f, 0f);
        Vector3 right = register.Right;
        Vector3 clerk = register.ToClerk;
        bool hasAny = false;
        CounterBox3D combined = default;
        foreach (Renderer renderer in item.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer is not (MeshRenderer or SkinnedMeshRenderer))
            {
                continue;
            }

            CounterBox3D part = CounterBoundsProjection.ProjectLocalBounds(
                renderer.localBounds,
                renderer.transform.localToWorldMatrix,
                origin,
                right,
                clerk
            );
            combined = hasAny ? UnionBoxes(combined, part) : part;
            hasAny = true;
        }

        if (hasAny)
        {
            return combined;
        }

        Bounds fallback =
            RegisterMode.BoundsOf(item)
            ?? throw new InvalidOperationException($"No renderer bounds for {item.name}.");
        return CounterBoundsProjection.ProjectWorldBounds(fallback, origin, right, clerk);
    }

    private static CounterBox3D UnionBoxes(CounterBox3D a, CounterBox3D b) =>
        new(
            Mathf.Min(a.MinX, b.MinX),
            Mathf.Max(a.MaxX, b.MaxX),
            Mathf.Min(a.MinY, b.MinY),
            Mathf.Max(a.MaxY, b.MaxY),
            Mathf.Min(a.MinUp, b.MinUp),
            Mathf.Max(a.MaxUp, b.MaxUp)
        );

    private static void VerifyUpright(Register register, CounterItem item, CounterBox3D box)
    {
        float up = Vector3.Dot(item.transform.up, Vector3.up);
        float cover = Vector3.Dot(-item.transform.forward, register.ToClerk);
        VerificationAssert.That(
            up > 0.98f && cover > 0.7f && Mathf.Abs(box.MinUp) < 0.01f,
            FormattableString.Invariant(
                $"Expected upright {item.product.Format} facing clerk and flush. up={up:F3}, cover={cover:F3}, base={box.MinUp:F4}."
            )
        );
    }

    private static void VerifyClearances(
        Register register,
        (CounterItem Item, CounterBox3D Box)[] items,
        PropOracle oracle,
        string phase
    )
    {
        for (int i = 0; i < items.Length; i++)
        {
            (CounterItem item, CounterBox3D box) = items[i];
            VerificationAssert.That(
                box.MinUp >= -0.002f,
                FormattableString.Invariant(
                    $"{phase}: {item.product.Format} sunk below tabletop base={box.MinUp:F4}m."
                )
            );
            VerifyInsideSupport(item, box, oracle.Support, phase);
            VerifyItemAgainstProps(item, box, oracle, phase);
            for (int j = 0; j < i; j++)
            {
                VerificationAssert.That(
                    !box.Intersects(items[j].Box, 0.0002f),
                    FormattableString.Invariant(
                        $"{phase}: {item.product.Format} overlaps {items[j].Item.product.Format}."
                    )
                );
            }
        }

        _ = register;
    }

    private static void VerifyInsideSupport(
        CounterItem item,
        CounterBox3D box,
        CounterZoneBounds support,
        string phase
    )
    {
        const float eps = 0.0015f;
        VerificationAssert.That(
            box.MinX >= support.MinX - eps
                && box.MaxX <= support.MaxX + eps
                && box.MinY >= support.MinY - eps
                && box.MaxY <= support.MaxY + eps,
            FormattableString.Invariant(
                $"{phase}: {item.product.Format} outside tabletop inset: x={box.MinX:F4}..{box.MaxX:F4} y={box.MinY:F4}..{box.MaxY:F4} vs support x={support.MinX:F4}..{support.MaxX:F4} y={support.MinY:F4}..{support.MaxY:F4}."
            )
        );
    }

    private static void VerifyItemAgainstProps(
        CounterItem item,
        CounterBox3D box,
        PropOracle oracle,
        string phase
    )
    {
        for (int k = 0; k < oracle.Props.Count; k++)
        {
            CounterPropObstacle prop = oracle.Props[k];
            CounterBox3D propBox = prop.AsBox3D();
            VerificationAssert.That(
                !box.Intersects(propBox, 0.0001f),
                FormattableString.Invariant(
                    $"{phase}: {item.product.Format} x={box.MinX:F4}..{box.MaxX:F4} y={box.MinY:F4}..{box.MaxY:F4} h={box.MinUp:F4}..{box.MaxUp:F4} overlaps prop {prop.Name} x={prop.MinX:F4}..{prop.MaxX:F4} y={prop.MinY:F4}..{prop.MaxY:F4} h={prop.MinUp:F4}..{prop.MaxUp:F4}."
                )
            );
            float sep = SignedBoxSeparation3D(box, propBox);
            if (sep < oracle.WorstSignedClearance)
            {
                oracle.WorstSignedClearance = sep;
                oracle.WorstPairLabel = $"{phase}:{item.product.Format}<->{prop.Name}";
            }
        }
    }

    private static float SignedBoxSeparation3D(CounterBox3D a, CounterBox3D b)
    {
        float dx = Mathf.Max(a.MinX - b.MaxX, b.MinX - a.MaxX);
        float dy = Mathf.Max(a.MinY - b.MaxY, b.MinY - a.MaxY);
        float du = Mathf.Max(a.MinUp - b.MaxUp, b.MinUp - a.MaxUp);
        return Mathf.Max(dx, Mathf.Max(dy, du));
    }

    private static void VerifyAbandon(Register register, CustomerAgent buyer, List<Product> basket)
    {
        VerificationAssert.That(
            register.Abandon(buyer).ToHashSet().SetEquals(basket)
                && !register.Busy
                && register.items.Count == 0
                && basket.All(static product => !product.TryGetComponent<CounterItem>(out _)),
            "Abandon did not return every product and clear its checkout component."
        );
    }

    private static bool IsBox(ProductFormat format) =>
        format is ProductFormat.Figure or ProductFormat.DakimakuraPack or ProductFormat.Game;
}
