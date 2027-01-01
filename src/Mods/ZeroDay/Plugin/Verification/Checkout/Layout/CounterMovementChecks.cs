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
    private static IEnumerator VerifyAstraRegressionsCoroutine(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> keep
    )
    {
        VerifyB1FourLegalBoxesPerf(shop, buyer, keep);

        var depth = Hshop.Game.Depth.DepthGame.Instance;
        var tillDef = depth.catalog.defs.First(static f => f.IsTill);
        var secondFx = depth.fixtures.Spawn(
            tillDef,
            new Hshop.Game.Depth.PlanPose(3f, 6f, 1),
            "__verify_second_till",
            null
        );
        Physics.SyncTransforms();
        try
        {
            Register till1 = shop.register;
            Register till2 = shop.tills.Second ?? till1;
            yield return RunLiveScenarioSuite(shop, till1, till2, buyer, keep);
        }
        finally
        {
            shop.tills.Remove();
            depth.fixtures.all.Remove(secondFx);
            Object.Destroy(secondFx.gameObject);
        }
    }

    private static void VerifyB1FourLegalBoxesPerf(
        ShopGame shop,
        CustomerAgent buyer,
        List<Product> keep
    )
    {
        string[] ids =
        [
            "figure_liselotte_figure",
            "figure_liselotte_figure",
            "dakimakura_daki_beach",
            "dakimakura_daki_beach",
        ];
        List<Product> ffkk = SpawnProductsByIdOrFormat(
            shop,
            keep,
            ids,
            [
                ProductFormat.Figure,
                ProductFormat.Figure,
                ProductFormat.DakimakuraPack,
                ProductFormat.DakimakuraPack,
            ]
        );
        Register register = shop.register;
        PropOracle oracle = BuildIndependentPropOracle(register);

        double begin1Ms = TimeSingleBeginAndVerify(register, buyer, ffkk, oracle);
        double begin2Ms = TimeSingleBeginAndVerify(register, buyer, ffkk, oracle);
        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout B1_FFKK_PERF begin1={begin1Ms:F2}ms begin2={begin2Ms:F2}ms items=4"
            )
        );
        VerificationAssert.That(
            begin1Ms < 15.0 && begin2Ms < 15.0,
            FormattableString.Invariant(
                $"B1 FFKK Begin exceeded 15 ms gate: begin1={begin1Ms:F2}ms begin2={begin2Ms:F2}ms."
            )
        );
    }

    private static double TimeSingleBeginAndVerify(
        Register register,
        CustomerAgent buyer,
        List<Product> basket,
        PropOracle oracle
    )
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool started = register.Begin(buyer, basket);
        sw.Stop();
        VerificationAssert.That(started, "B1 FFKK Begin rejected.");
        SettleForBatchCheck(register);
        (CounterItem Item, CounterBox3D Box)[] active = SampleActiveItemBoxes(register);
        VerificationAssert.That(
            active.Length == 4,
            $"B1 FFKK expected all 4 boxes visibly staged, observed {active.Length}."
        );
        VerifyClearances(register, active, oracle, "B1_FFKK");
        VerifyAbandon(register, buyer, basket);
        return sw.Elapsed.TotalMilliseconds;
    }

    private static readonly (
        string Name,
        bool UseSecondTill,
        ProductFormat[] Formats,
        bool Rapid
    )[] LiveRegressionCases =
    [
        (
            "M1_MDD_T2_Slow",
            true,
            [ProductFormat.Manga, ProductFormat.Doujin, ProductFormat.Doujin],
            false
        ),
        (
            "M1_MDD_T2_Rapid",
            true,
            [ProductFormat.Manga, ProductFormat.Doujin, ProductFormat.Doujin],
            true
        ),
        (
            "M1_GDGA_T1_Slow",
            false,
            [
                ProductFormat.Goods,
                ProductFormat.Doujin,
                ProductFormat.Goods,
                ProductFormat.Magazine,
            ],
            false
        ),
        (
            "M2_GDGD_T1_Slow",
            false,
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Doujin],
            false
        ),
        (
            "M2_GDGD_T1_Rapid",
            false,
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Doujin],
            true
        ),
        (
            "M3_KFG_T1_Slow",
            false,
            [ProductFormat.DakimakuraPack, ProductFormat.Figure, ProductFormat.Goods],
            false
        ),
        (
            "M3_KFG_T1_Rapid",
            false,
            [ProductFormat.DakimakuraPack, ProductFormat.Figure, ProductFormat.Goods],
            true
        ),
        ("M4_MM_T2_Rapid", true, [ProductFormat.Manga, ProductFormat.Manga], true),
        ("M4_MM_T1_Rapid", false, [ProductFormat.Manga, ProductFormat.Manga], true),
        (
            "M4_MMMM_T2_Rapid",
            true,
            [ProductFormat.Manga, ProductFormat.Manga, ProductFormat.Manga, ProductFormat.Manga],
            true
        ),
        (
            "M5_FDD_T1_Rapid",
            false,
            [ProductFormat.Figure, ProductFormat.Doujin, ProductFormat.Doujin],
            true
        ),
        (
            "M5_Eight_T1_Rapid",
            false,
            [
                ProductFormat.Figure,
                ProductFormat.DakimakuraPack,
                ProductFormat.Goods,
                ProductFormat.Manga,
                ProductFormat.Manga,
                ProductFormat.Doujin,
                ProductFormat.Doujin,
                ProductFormat.Tapestry,
            ],
            true
        ),
    ];

    private static IEnumerator RunLiveScenarioSuite(
        ShopGame shop,
        Register till1,
        Register till2,
        CustomerAgent buyer,
        List<Product> keep
    )
    {
        for (int i = 0; i < LiveRegressionCases.Length; i++)
        {
            var c = LiveRegressionCases[i];
            int offset = keep.Count;
            SpawnProducts(shop, keep, c.Formats);
            List<Product> basket = keep.GetRange(offset, c.Formats.Length);
            Register targetTill = c.UseSecondTill ? till2 : till1;
            int expectedActive = c.Formats.Length <= 4 ? c.Formats.Length : 0;
            yield return VerifyLiveMotionScenario(
                c.Name,
                targetTill,
                buyer,
                basket,
                c.Rapid,
                fixedLineOrder: false,
                expectedActiveCount: expectedActive
            );
        }

        yield return RunR2_1VisibilityParitySuite(shop, till1, buyer, keep);
    }

    private static IEnumerator RunR2_1VisibilityParitySuite(
        ShopGame shop,
        Register till1,
        CustomerAgent buyer,
        List<Product> keep
    )
    {
        yield return RunR2_1TimingPair(
            shop,
            till1,
            buyer,
            keep,
            "R2_1_GGDD_T1",
            ["goods_stand_rin", "goods_stand_rin", "doujin_sunkissed", "doujin_sunkissed"],
            [ProductFormat.Goods, ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Doujin]
        );
        yield return RunR2_1TimingPair(
            shop,
            till1,
            buyer,
            keep,
            "R2_1_GDGD_T1",
            ["goods_stand_rin", "doujin_sunkissed", "goods_stand_rin", "doujin_sunkissed"],
            [ProductFormat.Goods, ProductFormat.Doujin, ProductFormat.Goods, ProductFormat.Doujin]
        );
    }

    private static IEnumerator RunR2_1TimingPair(
        ShopGame shop,
        Register till1,
        CustomerAgent buyer,
        List<Product> keep,
        string prefix,
        string[] ids,
        ProductFormat[] formats
    )
    {
        List<Product> slow = SpawnProductsByIdOrFormat(shop, keep, ids, formats);
        yield return VerifyLiveMotionScenario(
            prefix + "_Slow",
            till1,
            buyer,
            slow,
            rapid: false,
            fixedLineOrder: true,
            expectedActiveCount: ids.Length
        );

        List<Product> rapid = SpawnProductsByIdOrFormat(shop, keep, ids, formats);
        yield return VerifyLiveMotionScenario(
            prefix + "_Rapid",
            till1,
            buyer,
            rapid,
            rapid: true,
            fixedLineOrder: true,
            expectedActiveCount: ids.Length
        );
    }

    private static IEnumerator VerifyLiveMotionScenario(
        string label,
        Register register,
        CustomerAgent buyer,
        List<Product> basket,
        bool rapid,
        bool fixedLineOrder,
        int expectedActiveCount
    )
    {
        VerificationAssert.That(register.Begin(buyer, basket), $"{label}: Begin rejected.");
        SettleForBatchCheck(register);
        PropOracle oracle = BuildIndependentPropOracle(register);
        int framesChecked = 0;
        for (int step = 0; step < basket.Count; step++)
        {
            CounterItem next =
                rapid && !fixedLineOrder
                    ? register
                        .items.Where(i => !register.Session.Lines[i.line].scanned)
                        .OrderByDescending(static i => i.restPos.y)
                        .First()
                    : register.items.First(i => i.product == basket[step]);
            VerificationAssert.That(
                register.Scan(next) >= 0,
                $"{label}: Scan rejected line {next.line}."
            );
            float dt = 0f;
            bool waitFull = !rapid || step == basket.Count - 1;
            do
            {
                yield return null;
                dt += Time.deltaTime;
                framesChecked++;
                VerifyLiveMotionFrame(label, step, dt, register, oracle);
            } while (
                dt < MaxAnimationWaitSeconds && (waitFull ? AnyItemMoving(register) : dt < 0.10f)
            );
        }

        int activeCount = VerifySettledPositions(label, register, expectedActiveCount);
        ModuleHost.Log?.LogInfo(
            FormattableString.Invariant(
                $"[ModProbeDiag] CounterGoodsLayout REGRESSION_PASS case={label} frames={framesChecked} active={activeCount}/{basket.Count} overlaps=0"
            )
        );
        VerifyAbandon(register, buyer, basket);
    }

    private static void VerifyLiveMotionFrame(
        string label,
        int step,
        float elapsed,
        Register register,
        PropOracle oracle
    )
    {
        (CounterItem Item, CounterBox3D Box)[] active = SampleActiveItemBoxes(register);
        for (int i = 0; i < active.Length; i++)
        {
            (CounterItem item, CounterBox3D box) = active[i];
            VerificationAssert.That(
                box.MinUp >= -0.003f,
                FormattableString.Invariant(
                    $"{label} step={step} t={elapsed:F4}s: {item.product.Format} line={item.line} below table MinUp={box.MinUp:F4}m."
                )
            );
            for (int p = 0; p < oracle.Props.Count; p++)
            {
                CounterPropObstacle prop = oracle.Props[p];
                VerificationAssert.That(
                    !box.Intersects(prop.AsBox3D(), 0.001f),
                    FormattableString.Invariant(
                        $"{label} step={step} t={elapsed:F4}s: {item.product.Format} line={item.line} hit prop {prop.Name} item={box} prop={prop.AsBox3D()}."
                    )
                );
            }

            for (int j = 0; j < i; j++)
            {
                VerificationAssert.That(
                    !box.Intersects(active[j].Box, 0.001f),
                    FormattableString.Invariant(
                        $"{label} step={step} t={elapsed:F4}s: {item.product.Format} line={item.line} (scanned={register.Session.Lines[item.line].scanned},mv={CounterMove.Moving(item.gameObject)},up={CounterUnderpassMove.IsMoving(item.gameObject)}) crossed {active[j].Item.product.Format} line={active[j].Item.line} (scanned={register.Session.Lines[active[j].Item.line].scanned},mv={CounterMove.Moving(active[j].Item.gameObject)},up={CounterUnderpassMove.IsMoving(active[j].Item.gameObject)}) a={box} b={active[j].Box}."
                    )
                );
            }
        }
    }

    private static int VerifySettledPositions(
        string label,
        Register register,
        int expectedActiveCount
    )
    {
        int activeAboveCounter = 0;
        for (int i = 0; i < register.items.Count; i++)
        {
            CounterItem item = register.items[i];
            if (item == null || !item.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (item.transform.position.y >= register.TopY - 0.5f)
            {
                activeAboveCounter++;
            }

            float err = Vector3.Distance(item.transform.position, item.restPos);
            VerificationAssert.That(
                err <= 0.002f,
                FormattableString.Invariant(
                    $"{label}: settled error {err:F4}m on line {item.line} ({item.product.Format})."
                )
            );
        }

        if (expectedActiveCount > 0)
        {
            VerificationAssert.That(
                activeAboveCounter == expectedActiveCount,
                FormattableString.Invariant(
                    $"{label}: expected {expectedActiveCount} active products above counter after scan queue drained, observed {activeAboveCounter}."
                )
            );
        }

        return activeAboveCounter;
    }

    private static List<Product> SpawnProductsByIdOrFormat(
        ShopGame shop,
        List<Product> keep,
        string[] preferredIds,
        ProductFormat[] fallbackFormats
    )
    {
        int offset = keep.Count;
        for (int i = 0; i < preferredIds.Length; i++)
        {
            CatalogueItem? match = shop.world.catalogue.Items.FirstOrDefault(item =>
                string.Equals(item.id, preferredIds[i], StringComparison.Ordinal)
            );
            CatalogueItem entry =
                match
                ?? shop.world.catalogue.Items.First(item => item.format == fallbackFormats[i]);
            Product product = shop.world.SpawnProduct(
                entry.id,
                shop.register.GoodsSpot,
                Quaternion.identity
            );
            VerificationAssert.That(product != null, $"Could not spawn {entry.id}.");
            keep.Add(product!);
        }

        return keep.GetRange(offset, preferredIds.Length);
    }
}
