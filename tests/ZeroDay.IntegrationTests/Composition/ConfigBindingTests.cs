using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.IntegrationTests.Composition.Sdk;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ConfigBindingTests
{
    [Fact]
    public void FirstRegistrationBindsTheTwentyOnePublicZeroDaySettings()
    {
        using var visualSnapshot = new SdkConsumptionTests.VisualConfigSnapshot();
        using TeardownScope hooks = PreserveConfigHooks();
        using var folder = new TemporaryDirectory();
        using var scope = new ManagedPatchCompilation();
        using var log = new ManualLogSource("config binding test");
        using var registry = new ModuleRegistry(
            ZeroDayPlugin.Guid,
            log,
            static () => { },
            static () => { }
        );
        var config = new ConfigFile(
            Path.Combine(folder.Path, "com.dojinshishop.zeroday.cfg"),
            saveOnInit: false
        );
        Func<int> originalMemory = CardArtPatch.ReadSystemMemoryMiB;

        try
        {
            CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
            registry.Register(new BepInExModConfig(config), ZeroDayModules.Create());

            Assert.Equal(0, registry.FailedModuleCount);
            Assert.Equal(
                new (string Section, string Key, object Value)[]
                {
                    ("CounterGoodsLayout", "WidenRegisterCounter", true),
                    ("FloorPlanSafeAreas", "MainDoorways", true),
                    ("FloorPlanSafeAreas", "ShopFront", true),
                    ("FloorPlanSafeAreas", "StairLanding", true),
                    ("Modules", "CounterGoodsLayout", true),
                    ("Modules", "CounterTapestry", true),
                    ("Modules", "FloorPlanSafeAreas", true),
                    ("Modules", "NpcRobotAi", true),
                    ("Modules", "ProtonPerf", true),
                    ("Modules", "VisibilityUi", true),
                    ("Modules", "VisualRendering", true),
                    ("ProtonPerf", "CardArtIdleSeconds", 20f),
                    ("ProtonPerf", "ShelfQuietSeconds", 0.30f),
                    ("VisualRendering", "BehindCameraSmallShadowCulling", true),
                    ("VisualRendering", "CustomItemsStaticFigures", ""),
                    ("VisualRendering", "DarkenNightSky", true),
                    ("VisualRendering", "FigureShadowProxy", false),
                    ("VisualRendering", "FigureVisualLod1", false),
                    ("VisualRendering", "IndoorRenderBudget", true),
                    ("VisualRendering", "PortalCulling", true),
                    ("VisualRendering", "SmoothStockShadows", true),
                },
                config
                    .Keys.OrderBy(key => key.Section, StringComparer.Ordinal)
                    .ThenBy(key => key.Key, StringComparer.Ordinal)
                    .Select(key => (key.Section, key.Key, config[key].BoxedValue))
            );
        }
        finally
        {
            CardArtPatch.ReadSystemMemoryMiB = originalMemory;
        }
    }

    [Fact]
    public void ExistingZeroDaySettingsPreserveDisabledModulesAndZeroWait()
    {
        using var visualSnapshot = new SdkConsumptionTests.VisualConfigSnapshot();
        using TeardownScope hooks = PreserveConfigHooks();
        using var folder = new TemporaryDirectory();
        string path = Path.Combine(folder.Path, "com.dojinshishop.zeroday.cfg");
        File.WriteAllText(
            path,
            """
            [Modules]
            CounterGoodsLayout = false
            CounterTapestry = false
            FloorPlanSafeAreas = false
            NpcRobotAi = false
            ProtonPerf = false
            VisibilityUi = false
            VisualRendering = false
            [FloorPlanSafeAreas]
            MainDoorways = false
            [ProtonPerf]
            ShelfQuietSeconds = 0
            """
        );
        var config = new ConfigFile(path, saveOnInit: false);
        using var log = new ManualLogSource("persisted config binding test");
        using var registry = new ModuleRegistry(
            ZeroDayPlugin.Guid,
            log,
            static () => { },
            static () => { }
        );

        registry.Register(new BepInExModConfig(config), ZeroDayModules.Create());

        Assert.Empty(registry.ActiveModuleIds);
        Assert.Equal(0, registry.FailedModuleCount);
        Assert.Equal(false, config["FloorPlanSafeAreas", "MainDoorways"].BoxedValue);
        Assert.Equal(0f, config["ProtonPerf", "ShelfQuietSeconds"].BoxedValue);
    }

    private static TeardownScope PreserveConfigHooks()
    {
        var cleanup = new TeardownScope();
        ConfigEntry<float>? idle = CardArtPatch.ConfiguredIdleSeconds;
        ConfigEntry<float>? quiet = StockRebuildPatch.QuietSeconds;
        ConfigEntry<bool>? widened = RegisterCounterWidth.Enabled;
        cleanup.Register(() => RegisterCounterWidth.Enabled = widened);
        cleanup.Register(() => CardArtPatch.ConfiguredIdleSeconds = idle);
        cleanup.Register(() => StockRebuildPatch.QuietSeconds = quiet);
        return cleanup;
    }
}
