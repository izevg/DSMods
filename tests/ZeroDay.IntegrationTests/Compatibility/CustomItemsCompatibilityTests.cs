using System;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CustomItemsCompatibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FurnitureRefreshRunsForeignPostfixAfterVetoAndSurvivesLocalUnload(bool foreignFirst)
    {
        using var journey = new FurnitureRefreshJourney();
        using IDisposable? first = foreignFirst ? journey.InstallForeign() : null;
        using var local = CustomItemsFixture.InstallFurniture();
        using IDisposable? second = foreignFirst ? null : journey.InstallForeign();

        journey.VerifyVetoAndSuccess();

        local.Dispose();
        journey.VerifyForeignSurvives();
        using var installedAgain = CustomItemsFixture.InstallFurniture();
        journey.VerifyVetoAndSuccess();
    }

    [Theory]
    [InlineData("Begin", false)]
    [InlineData("Begin", true)]
    [InlineData("ScanOne", false)]
    [InlineData("ScanOne", true)]
    [InlineData("Attach", false)]
    [InlineData("Attach", true)]
    [InlineData("OnGameInit", false)]
    [InlineData("OnGameInit", true)]
    public void ProductionIntersectionsKeepTheForeignOwnerThroughRebuildAndUnload(
        string method,
        bool foreignFirst
    ) => IntersectionJourney.Verify(method, foreignFirst);

    [Fact]
    public void FurnitureRefreshRollbackLeavesTheForeignWrapperCallable()
    {
        using var journey = new FurnitureRefreshJourney();
        using IDisposable foreign = journey.InstallForeign();

        Assert.Throws<InvalidOperationException>(() =>
            CustomItemsFixture.InstallFurniture(static () =>
                throw new InvalidOperationException("installation failed")
            )
        );

        journey.VerifyForeignSurvives();
    }

    [Fact]
    public void VisibilityLifecycleKeepsTheForeignScreenIdentifier()
    {
        var measurements = SyntheticScreenJourney.Run();

        Assert.Equal(4771, measurements.Id);
        Assert.Same(measurements.Expected, measurements.Actual);
        Assert.Equal(1, measurements.HideCount);
        Assert.True(measurements.Reopened);
        Assert.Equal(0, measurements.Subscribers);
    }

    [Theory]
    [InlineData(
        ProductFormat.FigureLoose,
        true,
        "custom-figure",
        CounterItemKind.UprightBox,
        0.075f
    )]
    [InlineData(
        ProductFormat.Goods,
        false,
        "custom-keychain",
        CounterItemKind.FlatStackable,
        0.21f
    )]
    [InlineData(
        ProductFormat.DakimakuraPack,
        false,
        "custom-pillow_pack",
        CounterItemKind.UprightBox,
        0.075f
    )]
    [InlineData(
        ProductFormat.Tapestry,
        false,
        "custom-tapestry",
        CounterItemKind.FlatStackable,
        0.21f
    )]
    public void CheckoutMeasuresLiveGeometryForCustomModelStandIns(
        ProductFormat format,
        bool boxOnly,
        string id,
        CounterItemKind kind,
        float depth
    )
    {
        var size = new Vector3(0.12f, 0.21f, 0.075f);

        CounterItemSpec measured = CheckoutShapes.Measure(format, boxOnly, id, size);

        Assert.Equal(kind, measured.Kind);
        Assert.Equal(0.12f, measured.Width, precision: 4);
        Assert.Equal(depth, measured.Depth, precision: 4);
    }

    [Fact]
    public void UnknownFormatWithVisibleGeometryDeclinesLocalLayout()
    {
        using var scene = new CounterRuntimeHarness();
        (UnityEngine.GameObject go, _) = scene.CreateGameObject();
        Hshop.Product product = scene.AddComponent<Hshop.Product>(go);
        product.format = (Hshop.ProductFormat)4771;
        Hshop.Game.CounterItem item = scene.AddComponent<Hshop.Game.CounterItem>(go);
        item.product = product;
        scene.AddRenderer(
            go,
            FakeUnityObject.CreateLive<UnityEngine.MeshRenderer>(),
            new UnityEngine.Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one),
            enabled: true,
            active: true
        );
        var measure = CounterRuntimeHarness.GetCompiled<
            Func<
                Hshop.Game.CounterItem,
                DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterProductGeometry
            >
        >(
            typeof(DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout.CounterProductGeometry),
            "Read",
            [typeof(Hshop.Game.CounterItem)]
        );

        Assert.False(measure(item).IsValid);
    }
}
