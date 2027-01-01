using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Metrics;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class RendererHotPathIntegrationTests
{
    private delegate bool UnseenPrefix(CounterItem item, ref string? result);

    [Fact]
    public void BoundsCombinesOnlyActiveEnabledNonParticleRenderersWithoutAllocating()
    {
        using var scene = new CounterRuntimeHarness();
        var (go, _) = scene.CreateGameObject();
        scene.AddRenderer(go, Mesh(), Box(1f), enabled: true, active: true);
        scene.AddRenderer(go, Mesh(), Box(3f), enabled: true, active: true);
        scene.AddRenderer(go, Mesh(), Box(20f), enabled: false, active: true);
        scene.AddRenderer(go, Mesh(), Box(30f), enabled: true, active: false);
        scene.AddRenderer(go, Particle(), Box(40f), enabled: true, active: true);
        var bounds = Compile<Func<GameObject, Bounds?>>("ActiveBounds", typeof(GameObject));
        Bounds? actual = null;

        long allocated = AllocationMeasurements.MeasureWarmedMinimum(() => actual = bounds(go));

        Assert.Equal(new Bounds(new Vector3(2f, 0f, 0f), new Vector3(4f, 2f, 2f)), actual);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void GoodAtFallsBackToDisabledAndInactiveMeshBoundsWithoutAllocating()
    {
        using var scene = new CounterRuntimeHarness();
        var (go, _) = scene.CreateGameObject();
        var item = scene.AddComponent<CounterItem>(go);
        scene.AddRenderer(go, Mesh(), Box(1f), enabled: false, active: true);
        scene.AddRenderer(go, Mesh(), Box(3f), enabled: false, active: false);
        scene.AddRenderer(go, Particle(), Box(30f), enabled: true, active: true);
        var bounds = Compile<Func<CounterItem, Bounds>>("GoodBounds", typeof(CounterItem));
        Bounds actual = default;

        long allocated = AllocationMeasurements.MeasureWarmedMinimum(() => actual = bounds(item));

        Assert.Equal(new Bounds(new Vector3(2f, 0f, 0f), new Vector3(4f, 2f, 2f)), actual);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void GoodAtUsesRestPositionWhenThereAreNoMeshRenderers()
    {
        using var scene = new CounterRuntimeHarness();
        var (go, _) = scene.CreateGameObject();
        var item = scene.AddComponent<CounterItem>(go);
        item.restPos = new Vector3(1f, 2f, 3f);
        scene.AddRenderer(go, Particle(), Box(30f), enabled: true, active: true);
        var bounds = Compile<Func<CounterItem, Bounds>>("GoodBounds", typeof(CounterItem));

        Bounds actual = bounds(item);

        Assert.Equal(new Bounds(item.restPos, new Vector3(0.2f, 0.04f, 0.2f)), actual);
    }

    [Theory]
    [InlineData(false, true, true, true, true, "not active")]
    [InlineData(true, false, true, true, false, "nothing to draw")]
    [InlineData(true, false, false, true, true, "renderers off")]
    [InlineData(true, true, true, false, true, "its LODGroup off")]
    [InlineData(true, true, false, true, true, "a level of detail off")]
    [InlineData(true, true, true, true, true, null)]
    public void UnseenPreservesVisibilityAndLodResultsWithoutAllocatingRendererArrays(
        bool active,
        bool withLod,
        bool rendererEnabled,
        bool lodEnabled,
        bool rendererActive,
        string? expected
    )
    {
        using var scene = new CounterRuntimeHarness();
        CounterItem item = VisibilityItem(
            scene,
            active,
            withLod,
            rendererEnabled,
            lodEnabled,
            rendererActive
        );
        var prefix = Compile<UnseenPrefix>(
            "Unseen",
            typeof(CounterItem),
            typeof(string).MakeByRefType()
        );
        string? actual = null;

        long allocated = AllocationMeasurements.MeasureWarmedMinimum(() =>
            prefix(item, ref actual)
        );

        Assert.Equal(expected, actual);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void DisabledAlternativeLodDoesNotReportAnEnabledProductAsMissing()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject();
        CounterItem item = scene.AddComponent<CounterItem>(go);
        Renderer active = Mesh();
        Renderer alternative = Mesh();
        scene.AddRenderer(go, active, Box(0f), enabled: true, active: true);
        scene.AddRenderer(go, alternative, Box(0f), enabled: false, active: true);
        var group = scene.AddComponent<LODGroup>(go);
        scene.ConfigureLod(
            group,
            true,
            new LOD(0.6f, [active]),
            new LOD(0.2f, [null!, alternative])
        );
        var unseen = Compile<UnseenPrefix>(
            "Unseen",
            typeof(CounterItem),
            typeof(string).MakeByRefType()
        );
        string? visibility = null;

        unseen(item, ref visibility);

        Assert.Null(visibility);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void InstalledDrawGoodsLeavesDisabledAlternativesAndIncompleteLodsAlone(
        bool missingRenderers,
        bool particles,
        bool visibleOutsideLods
    )
    {
        using var scene = new CounterRuntimeHarness();
        var (go, _) = scene.CreateGameObject();
        var item = scene.AddComponent<CounterItem>(go);
        var product = scene.AddComponent<Product>(go);
        item.product = product;
        product.data = FakeUnityObject.CreateLive<ProductData>();
        product.data.id = "test_draw_goods";
        product.data.format = product.format = ProductFormat.Figure;
        _ = scene.AddComponent<GameSpawned>(go);
        ShopGame shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.config = FakeUnityObject.CreateLive<GameConfig>();
        shop.config.productCatalog = FakeUnityObject.CreateLive<ProductCatalog>();
        shop.config.productCatalog.products = [product.data];
        using IDisposable currentShop = UnityRuntimeStubs.UseShopInstance(shop);
        var group = scene.AddComponent<LODGroup>(go);
        Renderer enabled = Mesh();
        Renderer alternative = particles ? Particle() : Mesh();
        scene.AddRenderer(go, enabled, Box(1f), enabled: true, active: true);
        scene.AddRenderer(go, alternative, Box(1f), enabled: false, active: true);
        bool lodEnabled = missingRenderers || particles || visibleOutsideLods;
        scene.ConfigureLod(
            group,
            lodEnabled,
            new LOD(0.5f, missingRenderers ? null : [alternative]),
            new LOD(0.1f, visibleOutsideLods ? [alternative] : [enabled])
        );
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        var session = new CheckoutSession();
        session.Lines.Add(new CheckoutLine());
        FakeUnityObject.SetField(register, nameof(Register.items), new List<CounterItem> { item });
        FakeUnityObject.SetField(register, "<Session>k__BackingField", session);
        var draw = AccessTools.DeclaredMethod(typeof(Register), nameof(Register.DrawGoods));
        using var native = new ExactPatchScope("tests.draw-goods.geometry");
        var seam = new HarmonyMethod(
            typeof(CounterRuntimeHarness),
            nameof(CounterRuntimeHarness.ReplaceUnityCalls)
        );
        native.Patch(
            AccessTools.DeclaredMethod(typeof(RegisterHotPathPatch), "NativeVisibilityIssue"),
            transpiler: seam
        );
        native.Patch(
            AccessTools.DeclaredMethod(typeof(RegisterHotPathPatch), "CanRepairLods"),
            transpiler: seam
        );
        native.Patch(
            AccessTools.DeclaredMethod(typeof(RegisterHotPathPatch), "IsNativeProduct"),
            transpiler: seam
        );
        using var compilation = new ManagedPatchCompilation(draw);
        using var repair = new ExactPatchScope("tests.draw-goods.reporting");
        repair.Patch(
            draw,
            transpiler: new HarmonyMethod(
                typeof(RendererHotPathIntegrationTests),
                nameof(ShimDrawEngineCalls)
            )
        );
        using var local = IntersectionJourney.InstallLocal(new ProtonPerfModule(), draw);

        compilation.GetWrapper<Action<Register, string>>()(register, "review");

        Assert.True(scene.RendererEnabled(enabled));
        Assert.False(scene.RendererEnabled(alternative));
        Assert.Equal(lodEnabled, scene.LodEnabled(group));
    }

    private static IEnumerable<CodeInstruction> ShimDrawEngineCalls(
        IEnumerable<CodeInstruction> incoming
    )
    {
        var log = AccessTools.DeclaredMethod(
            typeof(Debug),
            nameof(Debug.LogWarning),
            [typeof(object)]
        );
        var now = AccessTools.DeclaredPropertyGetter(typeof(Time), nameof(Time.time));
        foreach (CodeInstruction instruction in CounterRuntimeHarness.ReplaceUnityCalls(incoming))
        {
            if (instruction.Calls(log))
            {
                instruction.ReplaceWithCall(UnexpectedRepair);
            }
            else if (instruction.Calls(now))
            {
                instruction.ReplaceWithCall(Clock);
            }

            yield return instruction;
        }
    }

    private static void UnexpectedRepair(object _) =>
        throw new InvalidOperationException("Unverified DrawGoods repair.");

    private static float Clock() => 0f;

    private static CounterItem VisibilityItem(
        CounterRuntimeHarness scene,
        bool active,
        bool withLod,
        bool rendererEnabled,
        bool lodEnabled,
        bool rendererActive
    )
    {
        var (go, _) = scene.CreateGameObject(active: active);
        var item = scene.AddComponent<CounterItem>(go);
        Renderer renderer = Mesh();
        scene.AddRenderer(go, renderer, Box(1f), rendererEnabled, rendererActive);
        if (withLod)
        {
            LODGroup lod = scene.AddComponent<LODGroup>(go);
            scene.ConfigureLod(lod, lodEnabled, new LOD(0.1f, [null!, renderer]));
        }

        return item;
    }

    private static MeshRenderer Mesh() => FakeUnityObject.CreateLive<MeshRenderer>();

    private static Renderer Particle()
    {
        Type type = Type.GetType(
            "UnityEngine.ParticleSystemRenderer, UnityEngine.ParticleSystemModule",
            true
        )!;
        return (Renderer)FakeUnityObject.CreateLive(type);
    }

    private static Bounds Box(float x) => new(new Vector3(x, 0f, 0f), Vector3.one * 2f);

    private static T Compile<T>(string name, params Type[] parameters)
        where T : Delegate =>
        CounterRuntimeHarness.GetCompiled<T>(typeof(RegisterHotPathPatch), name, parameters);
}
