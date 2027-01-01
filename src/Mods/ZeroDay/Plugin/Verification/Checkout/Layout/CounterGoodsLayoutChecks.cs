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
    private const float MaxLiveUnderpassPeakUp = 0.05f;
    private const float MaxAnimationWaitSeconds = 2.0f;

    private static readonly string[] RequiredPropFamilies =
    [
        "POS",
        "Scanner",
        "CashTray",
        "CardTerminal",
        "Rack",
        "Printer",
        "BagStand",
    ];

    private sealed class PropOracle(CounterZoneBounds support, List<CounterPropObstacle> props)
    {
        internal CounterZoneBounds Support { get; } = support;
        internal List<CounterPropObstacle> Props { get; } = props;
        internal float WorstSignedClearance { get; set; } = float.PositiveInfinity;
        internal string WorstPairLabel { get; set; } = "none";
        internal float PeakUnderpassBaseUp { get; set; }
    }

    internal static IEnumerator Verify(ShopGame shop)
    {
        Register register = shop.register;
        VerificationAssert.That(
            register.Ready && !register.Busy,
            "Disposable checkout unavailable."
        );
        PropOracle oracle = BuildIndependentPropOracle(register);
        LogAndVerifyOracleFamilies(oracle);

        var buyerObject = new GameObject("CounterGoodsLayoutSmokeBuyer");
        buyerObject.SetActive(false);
        var buyer = buyerObject.AddComponent<CustomerAgent>();
        buyer.taste = new Taste();
        buyer.rng = new System.Random(1214);
        var basket = new List<Product>();
        bool scanCopies = Register.ScanCopiesTogether;
        RegisterLayout previousLayout = RegisterLayout.forced;
        try
        {
            Register.ScanCopiesTogether = false;
            yield return VerifySalesCoroutine(shop, buyer, basket, oracle);
        }
        finally
        {
            if (register.Customer == buyer)
            {
                register.Abandon(buyer);
            }

            RegisterLayout.Current = previousLayout;
            Register.ScanCopiesTogether = scanCopies;
            foreach (Product product in basket)
            {
                Object.Destroy(product.gameObject);
            }

            Object.Destroy(buyerObject);
        }

        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout ORACLE_SUMMARY props={oracle.Props.Count} worstSignedClearance={oracle.WorstSignedClearance:F4}m pair={oracle.WorstPairLabel} peakUnderpassBase={oracle.PeakUnderpassBaseUp:F4}m"
            )
        );

        yield return null;
        VerificationAssert.That(
            basket.All(static product => product == null) && buyerObject == null,
            "Abandoned test objects survived teardown."
        );
    }

    private static IEnumerator VerifySalesCoroutine(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> basket,
        PropOracle oracle
    )
    {
        SpawnBasket(shop, basket);
        RegisterLayout[] layouts = [RegisterLayout.CounterView, RegisterLayout.CustomerView];
        for (int i = 0; i < layouts.Length; i++)
        {
            RegisterLayout.Current = layouts[i];
            yield return VerifyLiveSale(shop.register, buyer, basket, oracle);
        }

        VerifyOverflowBagging(shop, buyer, basket, oracle);
        VerifyScanOrders(shop, buyer, basket, oracle);
        yield return VerifyAstraRegressionsCoroutine(shop, buyer, basket);
    }

    private static IEnumerator VerifyLiveSale(
        Register register,
        CustomerAgent buyer,
        List<Product> basket,
        PropOracle oracle
    )
    {
        VerificationAssert.That(
            register.Begin(buyer, basket),
            "Register rejected the mixed basket."
        );
        yield return VerifyLiveRevealMotion(register, oracle);

        (CounterItem Item, CounterBox3D Box)[] initial = SampleActiveItemBoxes(register);
        VerificationAssert.That(
            initial.Length == basket.Count,
            $"Expected all {basket.Count} mixed basket items visibly staged on counter, observed {initial.Length}."
        );
        VerifyClearances(register, initial, oracle, "RestAfterBegin");
        for (int i = 0; i < initial.Length; i++)
        {
            if (IsBox(initial[i].Item.product.Format))
            {
                VerifyUpright(register, initial[i].Item, initial[i].Box);
            }
        }

        CounterItem[] manga = register
            .items.Where(static item => item.product.Format == ProductFormat.Manga)
            .ToArray();
        CounterItem doujin = register.items.First(static item =>
            item.product.Format == ProductFormat.Doujin
        );
        CounterItem roll = register.items.First(static item =>
            item.product.Format == ProductFormat.Tapestry
        );

        var scanSw = System.Diagnostics.Stopwatch.StartNew();
        yield return ScanAndWaitFrames(register, manga[0], oracle, "ScanManga0", scanSw);
        double mangaScanMs = scanSw.Elapsed.TotalMilliseconds;
        float mangaBeforeY = manga[0].restPos.y;
        yield return VerifyLiveUnderpass(register, manga[0], doujin, mangaBeforeY, oracle, scanSw);
        double doujinScanMs = scanSw.Elapsed.TotalMilliseconds;
        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout B1_REFLOW_PERF layout={RegisterLayout.Current.id} manga0={mangaScanMs:F2}ms doujin={doujinScanMs:F2}ms"
            )
        );
        // First layout pass includes one-time Mono JIT compilation of scan/underpass paths;
        // enforce the strict warm reflow gate on the second layout pass.
        if (RegisterLayout.Current == RegisterLayout.CustomerView)
        {
            VerificationAssert.That(
                mangaScanMs < 10.0 && doujinScanMs < 10.0,
                FormattableString.Invariant(
                    $"Warm mixed-basket Scan reflow exceeded 10 ms gate: manga0={mangaScanMs:F2}ms doujin={doujinScanMs:F2}ms."
                )
            );
        }
        yield return ScanAndWaitFrames(register, manga[1], oracle, "ScanManga1");
        yield return ScanAndWaitFrames(register, roll, oracle, "ScanTapestry");

        VerifyAbandon(register, buyer, basket);
    }

    private static void SpawnBasket(ShopGame shop, List<Product> basket)
    {
        ProductFormat[] formats =
        [
            ProductFormat.Figure,
            ProductFormat.DakimakuraPack,
            ProductFormat.Game,
            ProductFormat.Manga,
            ProductFormat.Manga,
            ProductFormat.Doujin,
            ProductFormat.Doujin,
            ProductFormat.Tapestry,
        ];
        SpawnProducts(shop, basket, formats);
    }

    private static void SpawnProducts(ShopGame shop, List<Product> basket, ProductFormat[] formats)
    {
        foreach (ProductFormat format in formats)
        {
            CatalogueItem entry = shop.world.catalogue.Items.First(item => item.format == format);
            Product product = shop.world.SpawnProduct(
                entry.id,
                shop.register.GoodsSpot,
                Quaternion.identity
            );
            VerificationAssert.That(
                product != null && product.Format == format,
                $"Could not spawn {format}."
            );
            basket.Add(product!);
        }
    }
}
