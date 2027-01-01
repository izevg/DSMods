using System;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class CheckoutShapes
{
    internal static CounterItemSpec Measure(
        ProductFormat format,
        bool boxOnly,
        string id,
        Vector3 dimensions
    )
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject();
        Product product = scene.AddComponent<Product>(go);
        var data = FakeUnityObject.CreateLive<ProductData>();
        data.id = id;
        data.format = format;
        product.data = data;
        CounterItem item = scene.AddComponent<CounterItem>(go);
        item.product = product;
        var bounds = new Bounds(
            new Vector3(0f, dimensions.y * 0.5f, -dimensions.z * 0.5f),
            dimensions
        );
        if (boxOnly)
        {
            scene.AddBox(go, bounds);
        }
        else
        {
            scene.AddRenderer(
                go,
                FakeUnityObject.CreateLive<MeshRenderer>(),
                bounds,
                enabled: true,
                active: true
            );
        }

        var read = CounterRuntimeHarness.GetCompiled<Func<CounterItem, CounterProductGeometry>>(
            typeof(CounterProductGeometry),
            nameof(CounterProductGeometry.Read),
            [typeof(CounterItem)]
        );
        return read(item).Spec;
    }
}
