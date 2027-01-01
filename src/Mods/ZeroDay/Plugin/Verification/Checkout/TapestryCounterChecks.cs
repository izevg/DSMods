using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Domain.CounterTapestry;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DojinshiShop.ZeroDay.Verification;

internal static class TapestryCounterChecks
{
    internal static IEnumerator VerifyStandalone(ShopGame shop)
    {
        using IDisposable bypass = CounterGoodsLayoutModule.Suspend();
        yield return Verify(shop);
    }

    internal static IEnumerator Verify(ShopGame shop)
    {
        Register till = shop.register;
        VerificationAssert.That(till.Ready && !till.Busy, "Disposable checkout is unavailable.");
        var buyerObject = new GameObject("CounterTapestrySmokeBuyer");
        buyerObject.SetActive(false);
        var buyer = buyerObject.AddComponent<CustomerAgent>();
        buyer.taste = new Taste();
        buyer.rng = new System.Random(741);

        Product? tapestry = null;
        Product? copy = null;
        Product? doujin = null;
        bool oneView = RegisterMode.OneView;
        bool scanCopies = Register.ScanCopiesTogether;
        try
        {
            RegisterMode.OneView = true;
            Register.ScanCopiesTogether = false;
            tapestry = Spawn(shop, ProductFormat.Tapestry);
            copy = Spawn(shop, ProductFormat.Tapestry);
            doujin = Spawn(shop, ProductFormat.Doujin);

            var original = new OriginalTapestry(tapestry);
            Bounds unrolled = PickBounds(tapestry.gameObject);
            VerificationAssert.That(
                till.Begin(buyer, [tapestry, copy, doujin]),
                "Register.Begin rejected the smoke basket."
            );
            var (rolled, stackAdvance, roll) = VerifyCheckout(till, tapestry, copy, original);
            VerificationAssert.That(
                till.Abandon(buyer).Contains(tapestry) && !till.Busy,
                "Abandon did not return the tapestry."
            );
            original.VerifyRestored(tapestry);

            yield return null;
            VerificationAssert.That(roll == null, "Abandon left the temporary roll alive.");
            LogBounds(unrolled, rolled, stackAdvance);
        }
        finally
        {
            if (till.Customer == buyer)
            {
                till.Abandon(buyer);
            }
            RegisterMode.OneView = oneView;
            Register.ScanCopiesTogether = scanCopies;
            DestroyProduct(doujin);
            DestroyProduct(copy);
            DestroyProduct(tapestry);
            Object.Destroy(buyerObject);
        }
    }

    private static (Bounds Bounds, float StackAdvance, MeshRenderer Renderer) VerifyCheckout(
        Register till,
        Product tapestry,
        Product copy,
        OriginalTapestry original
    )
    {
        foreach (CounterItem item in till.items)
        {
            CounterMove.Stop(item.gameObject);
        }

        CounterItem rollItem = till.items.First(item => item.product == tapestry);
        MeshRenderer roll = VerifyRoll(tapestry, original);
        Transform copyRoll = copy.transform.Find(CounterTapestryVisual.ChildName);
        VerificationAssert.That(
            copyRoll != null
                && copyRoll.GetComponent<MeshFilter>().sharedMesh
                    == roll.GetComponent<MeshFilter>().sharedMesh,
            "Identical tapestry artwork rectangles did not reuse the rolled mesh."
        );
        Bounds rolled = VerifyCounterBounds(till, tapestry);
        VerifyUnscannedStack(till, rollItem);

        till.DrawGoods("verify");
        VerificationAssert.That(
            VerifyRoll(tapestry, original) == roll,
            "DrawGoods replaced the rolled renderer."
        );

        return (rolled, ScanRoll(till, rollItem), roll);
    }

    private static Product Spawn(ShopGame shop, ProductFormat format)
    {
        CatalogueItem entry = shop.world.catalogue.Items.First(item => item.format == format);
        Product product = shop.world.SpawnProduct(
            entry.id,
            shop.register.GoodsSpot,
            Quaternion.identity
        );
        VerificationAssert.That(
            product != null && product.Format == format,
            $"Could not spawn {format} {entry.id}."
        );
        return product!;
    }

    private static MeshRenderer VerifyRoll(Product tapestry, OriginalTapestry original)
    {
        Transform child = tapestry.transform.Find(CounterTapestryVisual.ChildName);
        VerificationAssert.That(
            child != null && child.gameObject.activeInHierarchy,
            "No active rolled tapestry child."
        );
        var renderer = child!.GetComponent<MeshRenderer>();
        VerificationAssert.That(
            renderer != null && renderer.enabled,
            "The rolled renderer is disabled."
        );
        VerificationAssert.That(
            original.Renderers.All(static entry => !entry.Renderer.enabled),
            "DrawGoods re-enabled unrolled renderers."
        );
        VerifyMaterials(renderer!, original.Cover);
        VerificationAssert.That(
            tapestry.TryGetComponent<LODGroup>(out var group)
                && group.enabled
                && group
                    .GetLODs()
                    .SelectMany(static lod => lod.renderers)
                    .SequenceEqual([renderer]),
            "The checkout LOD does not contain exactly the rolled renderer."
        );
        VerificationAssert.That(
            tapestry.TryGetComponent<BoxCollider>(out var box)
                && Vector3.Distance(box.center, new Vector3(0f, 0.125f, -0.022f)) < 0.0001f
                && Vector3.Distance(box.size, new Vector3(0.044f, 0.270f, 0.044f)) < 0.0001f,
            "The checkout collider does not fit the roll."
        );
        return renderer!;
    }

    private static void VerifyMaterials(MeshRenderer roll, Material originalCover)
    {
        Material[] materials = roll.sharedMaterials;
        VerificationAssert.That(
            materials.Length == 2
                && materials[0] == originalCover
                && materials[1] != null
                && materials[1] != originalCover,
            "The roll lacks the original cover artwork or its PVC trim."
        );
        Material trim = materials[1];
        if (trim.HasProperty("_BaseColor"))
        {
            var slot = new MaterialPropertyBlock();
            roll.GetPropertyBlock(slot, 1);
            VerificationAssert.That(
                !slot.isEmpty && slot.GetColor("_BaseColor") == trim.GetColor("_BaseColor"),
                "The checkout tint overrides the PVC trim's original color."
            );
        }
    }

    private static Bounds VerifyCounterBounds(Register till, Product tapestry)
    {
        Bounds bounds = PickBounds(tapestry.gameObject);
        float width = Vector3.Dot(bounds.size, Abs(till.Right));
        VerificationAssert.That(
            Mathf.Max(bounds.size.x, bounds.size.z) <= 0.30f
                && width <= 0.12f
                && bounds.size.y <= 0.08f,
            $"The tapestry has oversized picking bounds {bounds.size}."
        );
        VerificationAssert.That(
            !Over(till.BaggingSpot, bounds),
            "The unscanned roll overlaps BaggingSpot."
        );
        VerificationAssert.That(
            !Over(till.BagSpot, bounds),
            "The unscanned roll overlaps BagSpot."
        );
        VerificationAssert.That(
            till.BagStand != null
                && RegisterMode.BoundsOf(till.BagStand) is Bounds stand
                && !bounds.Intersects(stand),
            "The unscanned roll touches BagStand or the stand bounds are missing."
        );
        VerificationAssert.That(
            till.scanner != null && !Over(till.scanner.transform.position, bounds),
            "The unscanned roll overlaps the scanner or the scanner is missing."
        );
        return bounds;
    }

    private static void VerifyUnscannedStack(Register till, CounterItem roll)
    {
        CounterItem above = till.items[till.items.IndexOf(roll) + 1];
        float gap = above.restPos.y - roll.restPos.y;
        VerificationAssert.That(
            Mathf.Abs(gap - (RolledTapestrySpec.DiameterMeters + 0.001f)) < 0.0001f,
            $"The unscanned stack rose by {gap:F4} m over the roll."
        );
    }

    private static float ScanRoll(Register till, CounterItem roll)
    {
        float before = till.baggedHeight;
        VerificationAssert.That(till.Scan(roll) >= 0, "Register.Scan rejected the tapestry.");
        CounterMove.Stop(roll.gameObject);
        Vector3 expected =
            till.BaggingSpot + Vector3.up * (0.003f + before) - till.ToClerk * 0.004f;
        VerificationAssert.That(
            Vector3.Distance(roll.transform.position, expected) < 0.001f,
            "The scanned tapestry did not move to BaggingSpot."
        );
        float advance = till.baggedHeight - before;
        VerificationAssert.That(
            Mathf.Abs(advance - (RolledTapestrySpec.DiameterMeters + 0.001f)) < 0.0001f,
            $"The bagging stack rose by {advance:F4} m over the roll."
        );
        return advance;
    }

    private static Bounds PickBounds(GameObject go) =>
        RegisterMode.BoundsOf(go)
        ?? throw new InvalidOperationException($"No picking bounds for {go.name}.");

    private static bool Over(Vector3 point, Bounds bounds) =>
        bounds.Contains(new Vector3(point.x, bounds.center.y, point.z));

    private static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

    private static void DestroyProduct(Product? product)
    {
        if (product != null)
        {
            Object.Destroy(product.gameObject);
        }
    }

    private static void LogBounds(Bounds unrolled, Bounds rolled, float advance)
    {
        ModuleHost.Log?.LogInfo(
            string.Format(
                CultureInfo.InvariantCulture,
                "[ModProbeDiag] CounterTapestry world bounds (X x Y x Z m) unrolledUpright={0:F4}x{1:F4}x{2:F4} rolledOnCounter={3:F4}x{4:F4}x{5:F4} scanStackAdvance={6:F4}m",
                unrolled.size.x,
                unrolled.size.y,
                unrolled.size.z,
                rolled.size.x,
                rolled.size.y,
                rolled.size.z,
                advance
            )
        );
    }

    private sealed class OriginalTapestry
    {
        private readonly LOD[] _lods;
        private readonly bool _lodEnabled;
        private readonly float _lodSize;
        private readonly Vector3 _lodCenter;
        private readonly Vector3 _boxCenter;
        private readonly Vector3 _boxSize;

        internal OriginalTapestry(Product product)
        {
            Renderers = Array.ConvertAll(
                product.GetComponentsInChildren<Renderer>(includeInactive: true),
                static r => (r, r.enabled)
            );
            VerificationAssert.That(
                product.FindCoverSlot(),
                "Shipped tapestry has no cover artwork slot."
            );
            Cover = product.coverRenderer.sharedMaterials[product.coverSlot];
            VerificationAssert.That(
                product.TryGetComponent<LODGroup>(out var lod),
                "Shipped tapestry has no LODGroup."
            );
            _lods = lod!.GetLODs();
            _lodEnabled = lod.enabled;
            _lodSize = lod.size;
            _lodCenter = lod.localReferencePoint;
            VerificationAssert.That(
                product.TryGetComponent<BoxCollider>(out var box),
                "Shipped tapestry has no BoxCollider."
            );
            _boxCenter = box!.center;
            _boxSize = box.size;
        }

        internal (Renderer Renderer, bool Enabled)[] Renderers { get; }

        internal Material Cover { get; }

        internal void VerifyRestored(Product tapestry)
        {
            VerificationAssert.That(
                Renderers.All(static entry => entry.Renderer.enabled == entry.Enabled),
                "Abandon did not restore the original renderer enablement."
            );
            var lodGroup = tapestry.GetComponent<LODGroup>();
            LOD[] restored = lodGroup.GetLODs();
            VerificationAssert.That(
                restored.Length == _lods.Length
                    && restored
                        .Zip(
                            _lods,
                            static (actual, saved) =>
                                actual.screenRelativeTransitionHeight
                                    == saved.screenRelativeTransitionHeight
                                && actual.fadeTransitionWidth == saved.fadeTransitionWidth
                                && actual.renderers.SequenceEqual(saved.renderers)
                        )
                        .All(static equal => equal)
                    && lodGroup.enabled == _lodEnabled
                    && lodGroup.size == _lodSize
                    && lodGroup.localReferencePoint == _lodCenter,
                "Abandon did not restore the original LOD configuration."
            );
            var box = tapestry.GetComponent<BoxCollider>();
            VerificationAssert.That(
                box.center == _boxCenter && box.size == _boxSize,
                "Abandon did not restore the original BoxCollider."
            );
            VerificationAssert.That(
                tapestry.transform.Find(CounterTapestryVisual.ChildName) == null,
                "The temporary roll is still attached after Abandon."
            );
        }
    }
}
