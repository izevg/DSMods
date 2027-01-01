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
    private static IEnumerator VerifyLiveRevealMotion(Register register, PropOracle oracle)
    {
        float elapsed = 0f;
        int frames = 0;
        while (elapsed < MaxAnimationWaitSeconds)
        {
            frames++;
            bool anyMoving = false;
            for (int i = 0; i < register.items.Count; i++)
            {
                CounterItem item = register.items[i];
                if (!item.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (CounterMove.Moving(item.gameObject))
                {
                    anyMoving = true;
                }

                if (IsBox(item.product.Format))
                {
                    CounterBox3D box = ProjectProductBox(register, item.gameObject);
                    VerifyInsideSupport(item, box, oracle.Support, "RevealFrame");
                    VerifyItemAgainstProps(item, box, oracle, "RevealFrame");
                }
            }

            if (!anyMoving && frames > 1)
            {
                break;
            }

            yield return null;
            elapsed += Time.deltaTime;
        }

        VerificationAssert.That(
            elapsed < MaxAnimationWaitSeconds,
            $"Reveal animations did not finish within {MaxAnimationWaitSeconds:F1}s."
        );
    }

    private static IEnumerator ScanAndWaitFrames(
        Register register,
        CounterItem item,
        PropOracle oracle,
        string phase,
        System.Diagnostics.Stopwatch? scanTimer = null
    )
    {
        scanTimer?.Restart();
        int price = register.Scan(item);
        scanTimer?.Stop();
        VerificationAssert.That(price >= 0, $"Scan rejected {item.product.Format}.");
        float elapsed = 0f;
        int frames = 0;
        while (elapsed < MaxAnimationWaitSeconds)
        {
            frames++;
            if (!AnyItemMoving(register) && frames > 1)
            {
                break;
            }

            yield return null;
            elapsed += Time.deltaTime;
        }

        VerifyClearances(register, SampleActiveItemBoxes(register), oracle, phase);
    }

    private static IEnumerator VerifyLiveUnderpass(
        Register register,
        CounterItem manga,
        CounterItem doujin,
        float mangaBeforeY,
        PropOracle oracle,
        System.Diagnostics.Stopwatch? scanTimer = null
    )
    {
        scanTimer?.Restart();
        int price = register.Scan(doujin);
        scanTimer?.Stop();
        VerificationAssert.That(price >= 0, "Scan rejected late Doujin.");
        float elapsed = 0f;
        float peakBaseUp = 0f;
        int frames = 0;
        while (elapsed < MaxAnimationWaitSeconds)
        {
            frames++;
            CounterBox3D doujinBox = ProjectProductBox(register, doujin.gameObject);
            CounterBox3D mangaBox = ProjectProductBox(register, manga.gameObject);
            if (doujinBox.MinUp > peakBaseUp)
            {
                peakBaseUp = doujinBox.MinUp;
            }

            VerificationAssert.That(
                doujinBox.MinUp <= MaxLiveUnderpassPeakUp,
                FormattableString.Invariant(
                    $"Live Doujin underpass launched too high on frame {frames}: base={doujinBox.MinUp:F4}m > {MaxLiveUnderpassPeakUp:F2}m."
                )
            );
            VerifyInsideSupport(doujin, doujinBox, oracle.Support, "LiveUnderpass");
            VerifyItemAgainstProps(doujin, doujinBox, oracle, "LiveUnderpass");
            VerifyItemAgainstProps(manga, mangaBox, oracle, "LiveUnderpass");
            VerificationAssert.That(
                !doujinBox.Intersects(mangaBox, 0.0005f),
                FormattableString.Invariant(
                    $"Live Doujin underpass clipped Manga on frame {frames} (t={elapsed:F4}s, underpass={CounterUnderpassMove.IsMoving(doujin.gameObject)}, legacy={CounterMove.Moving(doujin.gameObject)}): doujin=({doujinBox.MinX:F4}..{doujinBox.MaxX:F4}, {doujinBox.MinY:F4}..{doujinBox.MaxY:F4}, {doujinBox.MinUp:F4}..{doujinBox.MaxUp:F4}) manga=({mangaBox.MinX:F4}..{mangaBox.MaxX:F4}, {mangaBox.MinY:F4}..{mangaBox.MaxY:F4}, {mangaBox.MinUp:F4}..{mangaBox.MaxUp:F4})."
                )
            );

            if (!AnyItemMoving(register) && frames > 1)
            {
                break;
            }

            yield return null;
            elapsed += Time.deltaTime;
        }

        if (peakBaseUp > oracle.PeakUnderpassBaseUp)
        {
            oracle.PeakUnderpassBaseUp = peakBaseUp;
        }

        VerifyUnderpassSettled(register, manga, doujin, mangaBeforeY, peakBaseUp, frames, oracle);
    }

    private static void VerifyUnderpassSettled(
        Register register,
        CounterItem manga,
        CounterItem doujin,
        float mangaBeforeY,
        float peakBaseUp,
        int frames,
        PropOracle oracle
    )
    {
        CounterBox3D finalDoujin = ProjectProductBox(register, doujin.gameObject);
        CounterBox3D finalManga = ProjectProductBox(register, manga.gameObject);
        float lift = manga.restPos.y - mangaBeforeY;
        float clearance = finalManga.MinUp - finalDoujin.MaxUp;
        VerificationAssert.That(
            Mathf.Abs(finalDoujin.MinUp) < 0.002f && lift > 0.001f && clearance >= -0.0002f,
            FormattableString.Invariant(
                $"Live Doujin underpass settle mismatch: base={finalDoujin.MinUp:F4}m lift={lift:F4}m clearance={clearance:F4}m peak={peakBaseUp:F4}m."
            )
        );
        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout {RegisterLayout.Current.id} LiveUnderpass frames={frames} peakBase={peakBaseUp:F4}m finalBase={finalDoujin.MinUp:F4}m lift={lift:F4}m clearance={clearance:F4}m"
            )
        );
        VerifyClearances(register, SampleActiveItemBoxes(register), oracle, "AfterLiveUnderpass");
    }

    private static void VerifyOverflowBagging(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> products,
        PropOracle oracle
    )
    {
        ProductFormat[] overflowFormats =
        [
            ProductFormat.Figure,
            ProductFormat.Figure,
            ProductFormat.Figure,
            ProductFormat.Figure,
            ProductFormat.Figure,
            ProductFormat.Figure,
            ProductFormat.DakimakuraPack,
            ProductFormat.DakimakuraPack,
        ];
        int offset = products.Count;
        SpawnProducts(shop, products, overflowFormats);
        List<Product> basket = products.GetRange(offset, overflowFormats.Length);
        Register register = shop.register;
        VerificationAssert.That(
            register.Begin(buyer, basket),
            "Register could not start the overflow basket."
        );

        int hiddenCount = 0;
        Vector3? firstSlot = null;
        CounterItem? firstItem = null;
        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem item = register.items[i];
            VerificationAssert.That(
                register.Scan(item) >= 0,
                $"Overflow bagging blocked scan of {item.product.Format}."
            );
            SettleForBatchCheck(register);
            if (!item.gameObject.activeInHierarchy)
            {
                hiddenCount++;
                continue;
            }

            if (firstItem is null)
            {
                firstItem = item;
                firstSlot = item.restPos;
            }

            VerifyClearances(register, SampleActiveItemBoxes(register), oracle, "OverflowBagging");
        }

        VerificationAssert.That(
            hiddenCount > 0 && firstItem != null && firstItem!.restPos == firstSlot,
            $"Expected overflow to hide excess boxes without disturbing first slot (hidden={hiddenCount})."
        );
        VerifyAbandon(register, buyer, basket);
        VerificationAssert.That(
            basket.All(static product => product.gameObject.activeSelf),
            "Abandon did not restore visually stowed overflow products."
        );
    }

    private static void VerifyScanOrders(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> basket,
        PropOracle oracle
    )
    {
        ProductFormat[][] orders =
        [
            [ProductFormat.Manga, ProductFormat.Goods, ProductFormat.Doujin],
            [ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.TcgBox],
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Doujin],
            [
                ProductFormat.Goods,
                ProductFormat.Doujin,
                ProductFormat.Goods,
                ProductFormat.Magazine,
            ],
            [
                ProductFormat.Tapestry,
                ProductFormat.Doujin,
                ProductFormat.Goods,
                ProductFormat.Doujin,
            ],
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Manga],
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Tapestry],
            [ProductFormat.Goods, ProductFormat.Magazine, ProductFormat.Tapestry],
            [ProductFormat.TcgBox, ProductFormat.Doujin],
            [ProductFormat.TcgBox, ProductFormat.Magazine],
        ];
        for (int i = 0; i < orders.Length; i++)
        {
            VerifyScanOrder(shop, buyer, basket, orders[i], oracle);
        }
    }

    private static void VerifyScanOrder(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> products,
        ProductFormat[] order,
        PropOracle oracle
    )
    {
        int offset = products.Count;
        SpawnProducts(shop, products, order);
        List<Product> basket = products.GetRange(offset, order.Length);
        Register register = shop.register;
        VerificationAssert.That(
            register.Begin(buyer, basket),
            "Register rejected a scan-order basket."
        );
        for (int i = 0; i < basket.Count; i++)
        {
            Product product = basket[i];
            CounterItem item = register.items.First(candidate => candidate.product == product);
            VerificationAssert.That(
                register.Scan(item) >= 0,
                $"Scan rejected {product.Format} in scan order."
            );
            SettleForBatchCheck(register);
            VerificationAssert.That(
                item.gameObject.activeInHierarchy,
                $"{product.Format} went into hidden overflow in scan order {string.Join(", ", order)}."
            );
            VerifyClearances(register, SampleActiveItemBoxes(register), oracle, "ScanOrder");
        }

        VerifyAbandon(register, buyer, basket);
    }

    private static bool AnyItemMoving(Register register)
    {
        for (int i = 0; i < register.items.Count; i++)
        {
            GameObject go = register.items[i].gameObject;
            if (
                CounterMove.Moving(go)
                || CounterUnderpassMove.IsMoving(go)
                || (go.TryGetComponent(out CounterMovePath path) && path.enabled)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static void SettleForBatchCheck(Register register)
    {
        for (int i = 0; i < register.items.Count; i++)
        {
            GameObject go = register.items[i].gameObject;
            CounterMove.Stop(go);
            CounterMovePath.FinishIfPending(go);
            CounterUnderpassMove.FinishIfPending(go);
        }
    }
}
