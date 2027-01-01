using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class PriceySinglesContractTests
{
    private static readonly TcgSet ProviderSet = new() { id = "csprobe" };
    private const string PriceyCardId = "test_01";
    private const string CheapCardId = "test_02";
    private const string PriceyProductId = "tcgs_test_01";
    private const string CheapProductId = "tcgs_test_02";

    [Fact]
    public void ProviderSingleClosesOnThirdSameDaySaleAndKeepsIndependentOverrides()
    {
        var savedCache = new Dictionary<string, TcgSet>(TcgSet.cache, StringComparer.Ordinal);
        TcgGame? savedTcg = TcgGame.Instance;
        using var provider = new ExactPatchScope("tests.pricey.provider");
        try
        {
            SeedShippedSetCache();
            SeedProviderSet();
            var shop = FakeUnityObject.CreateLive<ShopGame>();
            shop.state = new GameState
            {
                catalogue = new Catalogue(),
                clock = new GameClock { day = 5 },
                sales = [],
            };
            var tcg = FakeUnityObject.CreateLive<TcgGame>();
            tcg.game = shop;
            tcg.collection = new TcgCollection();
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), tcg);
            InstallProvider(provider);
            PromoDisplayPatches.Publish(shop, tcg);
            using var local = VisibilityPatchFixture.Install(
                AccessTools.DeclaredMethod(typeof(Catalogue), nameof(Catalogue.Add))
            );

            CatalogueItem item = RegisterSingle(shop.state.catalogue, "tcgs_csprobe_001", 0.5f);
            CatalogueItem independent = RegisterSingle(
                shop.state.catalogue,
                "tcgs_csprobe_002",
                0.7f
            );
            RecordSalesThenRefresh(shop.state, item);

            Assert.Equal(3, tcg.priceySoldToday);
            Assert.Equal(0f, item.appeal["collector"]);
            Assert.Equal(0.7f, independent.appeal["collector"]);
            var replacement = FakeUnityObject.CreateLive<TcgGame>();
            replacement.game = shop;
            replacement.collection = new TcgCollection();
            FakeUnityObject.SetStaticProperty(
                typeof(TcgGame),
                nameof(TcgGame.Instance),
                replacement
            );
            var init = new PromoDisplayPatches.Init(null, tcg) { Created = replacement };
            PromoDisplayPatches.AfterInit(shop, init, __runOriginal: false);
            Assert.Equal(0, replacement.priceySoldToday);
            PromoDisplayPatches.AfterInit(shop, init, __runOriginal: true);
            Assert.Equal(3, replacement.priceySoldToday);
        }
        finally
        {
            PromoDisplayPatches.Deactivate();
            TcgSet.cache.Clear();
            foreach (var entry in savedCache)
            {
                TcgSet.cache.Add(entry.Key, entry.Value);
            }

            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }

    private static void SeedProviderSet()
    {
        ProviderSet.cards.Clear();
        ProviderSet.byId.Clear();
        foreach (string id in new[] { "csprobe_001", "csprobe_002" })
        {
            var card = new TcgCardDef
            {
                id = id,
                rarity = new TcgRarity { id = "SSR" },
            };
            ProviderSet.cards.Add(card);
            ProviderSet.byId.Add(id, card);
        }
    }

    private static void InstallProvider(ExactPatchScope provider)
    {
        provider.Patch(
            AccessTools.DeclaredMethod(typeof(TcgSet), nameof(TcgSet.LoadShipped)),
            postfix: new HarmonyMethod(typeof(PriceySinglesContractTests), nameof(WithProviderSet))
        );
        provider.Patch(
            AccessTools.DeclaredMethod(typeof(TcgSet), nameof(TcgSet.Load)),
            prefix: new HarmonyMethod(typeof(PriceySinglesContractTests), nameof(TryProviderSet))
        );
    }

    private static void WithProviderSet(ref IEnumerable<TcgSet> __result) =>
        __result = __result.Append(ProviderSet);

    private static bool TryProviderSet(string setId, ref TcgSet __result)
    {
        if (!string.Equals(setId, ProviderSet.id, StringComparison.Ordinal))
        {
            return true;
        }

        __result = ProviderSet;
        return false;
    }

    private static CatalogueItem RegisterSingle(Catalogue catalogue, string id, float appeal)
    {
        var item = new CatalogueItem
        {
            id = id,
            format = ProductFormat.TcgSingle,
            retail = 6500,
        };
        item.appeal.Add("collector", appeal);
        catalogue.Add(item);
        return item;
    }

    private static void RecordSalesThenRefresh(GameState state, CatalogueItem item)
    {
        state.sales.AddRange(
            [
                new SaleRecord { day = 4, productId = item.id },
                new SaleRecord { day = 5, productId = item.id },
                new SaleRecord { day = 5, productId = item.id },
                new SaleRecord { day = 5, productId = item.id },
            ]
        );
        _ = RegisterSingle(state.catalogue, "tcgs_csprobe_002_p", 0.5f);
    }

    [Fact]
    public void RestorePriceyLimitKeepsPriceySinglesOpenBelowThreeSameDaySales()
    {
        RunRestorePriceyLimitScenario(
            sales:
            [
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 4, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = CheapProductId },
            ],
            expectedCount: 2,
            expectedCollectorAppeal: TcgSingles.PriceyAppeal["collector"]
        );
    }

    [Fact]
    public void RestorePriceyLimitClosesPriceySinglesAtThreeSameDaySales()
    {
        RunRestorePriceyLimitScenario(
            sales:
            [
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = PriceyProductId },
            ],
            expectedCount: 3,
            expectedCollectorAppeal: 0f
        );
    }

    [Fact]
    public void ARecognizedSingleRegisteredAfterInitReconcilesRecordedSales()
    {
        RunRestorePriceyLimitScenario(
            [
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = PriceyProductId },
                new SaleRecord { day = 5, productId = PriceyProductId },
            ],
            expectedCount: 3,
            expectedCollectorAppeal: 0f,
            registerLate: true
        );
    }

    private static void RunRestorePriceyLimitScenario(
        List<SaleRecord> sales,
        int expectedCount,
        float expectedCollectorAppeal,
        bool registerLate = false
    )
    {
        var savedCache = new Dictionary<string, TcgSet>(TcgSet.cache, StringComparer.Ordinal);
        TcgGame? savedTcg = TcgGame.Instance;
        try
        {
            SeedShippedSetCache();

            Catalogue catalogue = new();
            CatalogueItem priceyItem = new()
            {
                id = PriceyProductId,
                format = ProductFormat.TcgSingle,
                retail = TcgSingles.PriceyYen + 1000,
            };
            priceyItem.appeal["collector"] = TcgSingles.PriceyAppeal["collector"];
            if (!registerLate)
            {
                catalogue.Add(priceyItem);
            }

            CatalogueItem cheapItem = new()
            {
                id = CheapProductId,
                format = ProductFormat.TcgSingle,
                retail = 1000,
            };
            cheapItem.appeal["collector"] = 0.95f;
            catalogue.Add(cheapItem);

            GameState state = new()
            {
                catalogue = catalogue,
                clock = new GameClock { day = 5 },
                sales = sales,
            };

            ShopGame shop = FakeUnityObject.CreateLive<ShopGame>();
            shop.state = state;
            TcgGame tcg = FakeUnityObject.CreateLive<TcgGame>();
            tcg.game = shop;
            tcg.collection = new TcgCollection();

            using IDisposable _ = UnityRuntimeStubs.UseShopInstance(shop);
            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), tcg);

            using IDisposable? late = registerLate
                ? VisibilityPatchFixture.Install(
                    AccessTools.DeclaredMethod(typeof(Catalogue), nameof(Catalogue.Add))
                )
                : null;
            PromoDisplayPatches.Publish(shop, tcg);
            if (registerLate)
            {
                Assert.Equal(0, tcg.priceySoldToday);
                catalogue.Add(priceyItem);
            }

            Assert.Equal(expectedCount, tcg.priceySoldToday);
            Assert.Equal(
                expectedCollectorAppeal,
                catalogue.Get(PriceyProductId).appeal["collector"]
            );
        }
        finally
        {
            PromoDisplayPatches.Deactivate();
            TcgSet.cache.Clear();
            foreach (KeyValuePair<string, TcgSet> kv in savedCache)
            {
                TcgSet.cache[kv.Key] = kv.Value;
            }

            FakeUnityObject.SetStaticProperty(typeof(TcgGame), nameof(TcgGame.Instance), savedTcg);
        }
    }

    private static void SeedShippedSetCache()
    {
        TcgSet.cache.Clear();
        var set = new TcgSet { id = TcgSet.Shipped[0], code = "TST" };
        set.cards.Add(
            new TcgCardDef
            {
                id = PriceyCardId,
                en = "Pricey Test Card",
                ja = "高額カード",
                value = 6000,
                rarity = new TcgRarity { id = "SSR", index = 4 },
            }
        );
        set.cards.Add(
            new TcgCardDef
            {
                id = CheapCardId,
                en = "Cheap Test Card",
                ja = "通常カード",
                value = 1000,
                rarity = new TcgRarity { id = "C", index = 0 },
            }
        );

        TcgSet.cache[TcgSet.Shipped[0]] = set;
        foreach (TcgCardDef card in set.cards)
        {
            set.byId.Add(card.id, card);
        }

        for (int i = 1; i < TcgSet.Shipped.Length; i++)
        {
            TcgSet.cache[TcgSet.Shipped[i]] = null!;
        }
    }
}
