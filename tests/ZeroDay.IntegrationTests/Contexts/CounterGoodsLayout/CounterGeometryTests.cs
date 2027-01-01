using System;
using System.Linq;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.CounterIntegrationFixtures;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class CounterGeometryTests
{
    [Theory]
    [InlineData(ProductFormat.DakimakuraPack, CounterItemKind.UprightBox)]
    [InlineData(ProductFormat.Figure, CounterItemKind.UprightBox)]
    [InlineData(ProductFormat.FigureLoose, CounterItemKind.UprightBox)]
    [InlineData(ProductFormat.Game, CounterItemKind.UprightBox)]
    [InlineData(ProductFormat.TcgBox, CounterItemKind.UprightBox)]
    [InlineData(ProductFormat.Doujin, CounterItemKind.FlatBase)]
    [InlineData(ProductFormat.Magazine, CounterItemKind.FlatBase)]
    [InlineData(ProductFormat.Manga, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.Dvd, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.Goods, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.TcgPack, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.TcgSingle, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.Dakimakura, CounterItemKind.FlatStackable)]
    [InlineData(ProductFormat.Tapestry, CounterItemKind.RolledScroll)]
    public void CheckoutGeometryUsesTheShippingFormatAndLocalAxes(
        ProductFormat format,
        CounterItemKind expectedKind
    )
    {
        Vector3 size = CheckoutSize(format);
        bool upright = expectedKind == CounterItemKind.UprightBox;
        var expected = new CounterItemSpec(
            12,
            expectedKind,
            size.x,
            upright ? size.z : size.y,
            upright ? size.y : size.z,
            CanStandOnEnd: format == ProductFormat.TcgBox
        );

        CounterItemSpec described = CounterProductGeometry.Describe(format, 12, size);

        Assert.Equal(expected, described);
    }

    [Fact]
    public void CachedGeometryRemeasuresAChildThatMovesAtTheSameProductScale()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, Transform root) = scene.CreateGameObject();
        CounterItem item = scene.AddComponent<CounterItem>(go);
        item.product = scene.AddComponent<Product>(go);
        item.product.format = ProductFormat.TcgBox;
        scene.AddBox(go, new Bounds(Vector3.zero, Vector3.one * 0.10f));
        (GameObject child, Transform childTransform) = scene.CreateGameObject(
            new Vector3(0.15f, 0f, 0f)
        );
        scene.SetParent(childTransform, root);
        scene.AddBox(child, new Bounds(Vector3.zero, Vector3.one * 0.10f));
        var read = CounterRuntimeHarness.GetCompiled<Func<CounterItem, CounterProductGeometry>>(
            typeof(CounterProductGeometry),
            nameof(CounterProductGeometry.Read),
            [typeof(CounterItem)]
        );
        CounterProductGeometry original = read(item);

        scene.SetPose(child, new Vector3(0.35f, 0f, 0f), Quaternion.identity);
        CounterProductGeometry changed = read(item);

        Assert.Equal(original.CachedScale, changed.CachedScale);
        Assert.False(changed.SameGeometry(original));
        Assert.Equal(0.45f, changed.Spec.Width, precision: 4);
    }

    [Fact]
    public void UnrolledTapestryKeepsItsMeasuredFlatDimensions()
    {
        Vector3 size = ProductFormats.Size(ProductFormat.Tapestry);
        var expected = new CounterItemSpec(
            6,
            CounterItemKind.FlatStackable,
            size.x,
            size.y,
            size.z
        );

        CounterItemSpec described = CounterProductGeometry.Describe(
            ProductFormat.Tapestry,
            6,
            size
        );

        Assert.Equal(expected, described);
    }

    [Fact]
    public void ShippingMixedSaleKeepsBoxCoversFacingClerk()
    {
        ProductFormat[] formats =
        [
            ProductFormat.Figure,
            ProductFormat.DakimakuraPack,
            ProductFormat.Game,
            ProductFormat.Doujin,
            ProductFormat.Doujin,
            ProductFormat.Manga,
            ProductFormat.Tapestry,
            ProductFormat.Manga,
        ];
        CounterItemSpec[] basket = formats
            .Select(
                static (format, i) =>
                    CounterProductGeometry.Describe(format, i, CheckoutSize(format))
            )
            .ToArray();

        var plan = CounterLayoutPlanner.PlanUnscanned(basket, CounterZoneBounds.Unscanned);
        CounterPlacement[] boxes = plan.Where(static placement => placement.LineIndex < 3)
            .ToArray();

        Assert.Equal(basket.Length, plan.Count);
        Assert.Equal(3, boxes.Length);
        Assert.All(
            boxes,
            box =>
            {
                Assert.True(box.Upright);
                Assert.Equal(0f, box.BaseUp);
                Assert.InRange(MathF.Abs(box.YawDeg), 0f, 1.5f);
                Assert.Equal(ProductFormats.Size(formats[box.LineIndex]).y, box.Height);
            }
        );
    }
}
