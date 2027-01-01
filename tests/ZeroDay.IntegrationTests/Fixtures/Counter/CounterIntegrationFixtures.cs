using System;
using System.Linq;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class CounterIntegrationFixtures
{
    internal static CounterSurface SmallTillSurface() =>
        new(
            new CounterZoneBounds(-0.4497f, 0.7997f, -0.3097f, 0.2897f),
            [
                new("CardTerminal_LOD0", 0.052f, 0.140f, -0.27802f, -0.11356f, -0.0035f, 0.1055f),
                new("CashTray_LOD0", 0.2475f, 0.4625f, -0.265f, -0.115f, -0.0035f, 0.0165f),
                new("POS_LOD0", -0.2675f, 0.068f, -0.050f, 0.175f, -0.0035f, 0.38802f),
                new("ScannerStand_LOD0", 0.1478f, 0.2522f, 0.0628f, 0.1672f, -0.0035f, 0.05662f),
                new("Scanner", 0.16823f, 0.23177f, 0.07134f, 0.181f, 0.01532f, 0.1698f),
                new("cab_scan_coil", 0.04194f, 0.19763f, 0.17237f, 0.22139f, -0.0034f, 0.0098f),
                new("Printer_LOD0", 0.6645f, 0.8055f, -0.04372f, 0.12393f, -0.0035f, 0.14034f),
                new("cab_prn1", 0.63565f, 0.71624f, -0.04357f, -0.00813f, -0.01187f, 0.01035f),
                new("RegisterBagStand", 0.6208f, 0.8185f, 0.1580f, 0.3008f, 0.0f, 0.045f),
            ],
            useSoftAnchors: true
        );

    internal static (GameObject Go, CounterItem Item) CreateCheckoutProduct(
        CounterRuntimeHarness harness,
        int line,
        ProductFormat format,
        Vector3? measuredSize = null
    )
    {
        (GameObject go, _) = harness.CreateGameObject();
        Product product = harness.AddComponent<Product>(go);
        product.format = format;
        Vector3 size = measuredSize ?? CheckoutSize(format);
        var renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        harness.AddRenderer(
            go,
            renderer,
            new Bounds(new Vector3(0f, size.y / 2f, -size.z / 2f), size),
            enabled: true,
            active: true
        );
        CounterItem item = harness.AddComponent<CounterItem>(go);
        item.line = line;
        item.product = product;
        return (go, item);
    }

    internal static void SimulateShippingScan(
        Register register,
        CheckoutLine[] lines,
        GameObject productGo,
        CounterItem item
    )
    {
        lines[item.line].scanned = true;
        CounterRuntimeHarness.InvokeStopAtScan(productGo, register, item);
        CounterRuntimeHarness.InvokeScan(register, item);
    }

    internal static void AdvanceFrames(CounterRuntimeHarness harness, int count)
    {
        for (int i = 0; i < count; i++)
        {
            harness.StepFrame(1f / 60f);
        }
    }

    internal static Register CreateRegisterWithSession(
        CheckoutStep step,
        CheckoutLine[] lines,
        CounterItem[] items
    )
    {
        var register = (Register)
            System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Register));
        var session = (CheckoutSession)
            System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
                typeof(CheckoutSession)
            );
        FakeUnityObject.SetField(session, "<Step>k__BackingField", step);
        FakeUnityObject.SetField(session, nameof(CheckoutSession.Lines), lines.ToList());
        FakeUnityObject.SetField(register, "<Session>k__BackingField", session);
        FakeUnityObject.SetField(register, "items", items.ToList());
        foreach (CounterItem item in items)
        {
            item.register = register;
        }

        return register;
    }

    internal static Vector3 CheckoutSize(ProductFormat format) =>
        format == ProductFormat.Tapestry
            ? new Vector3(0.044f, 0.270f, 0.044f)
            : ProductFormats.Size(format);
}
