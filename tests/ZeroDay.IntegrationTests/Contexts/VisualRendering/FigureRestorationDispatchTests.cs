using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.Build;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class FigureRestorationDispatchTests
{
    private sealed class DummyLodRuntime : IAsyncMeshLodRuntime
    {
        public bool HasActiveReadback => false;

        public PortResult<long> TrySubmit(MeshLodRequest request) => new(PortStatus.Busy, 0);

        public void Pump(int frame) { }

        public void Cancel(long ticket) { }

        public void Dispose() { }
    }

    [Fact]
    public void RequiredConsumersHaveFirstPriorityRestorationAndUnpatchCleanly()
    {
        const string owner = "tests.visual-rendering.restoration";
        var module = new VisualRenderingModule();
        PatchPlan plan = module.CreatePatchPlan();
        using var compilation = new ManagedPatchCompilation();
        var consumers = new[]
        {
            AccessTools.DeclaredMethod(typeof(InspectMode), "Lift"),
            AccessTools.DeclaredMethod(typeof(InspectMode), nameof(InspectMode.End)),
            AccessTools.DeclaredMethod(typeof(SlotPlacer), nameof(SlotPlacer.Detach)),
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Product)]
            ),
            AccessTools.DeclaredMethod(
                typeof(PlayerHands),
                nameof(PlayerHands.Pickup),
                [typeof(Carryable)]
            ),
            AccessTools.DeclaredMethod(typeof(PlayerHands), nameof(PlayerHands.AddToStack)),
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.Pickup)),
            AccessTools.DeclaredMethod(typeof(Carryable), nameof(Carryable.HoldAt)),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin)),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Bag)),
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)]
            ),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.SetLook)),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.SetData)),
            AccessTools.DeclaredMethod(typeof(Product), nameof(Product.Apply)),
            AccessTools.DeclaredMethod(typeof(Product), "OnDisable"),
            AccessTools.DeclaredMethod(typeof(ShelfItem), "OnDisable"),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Stock)),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Rebuild)),
            AccessTools.DeclaredMethod(typeof(HsRenderBudget), nameof(HsRenderBudget.Restore)),
        };
        using (PatchLease lease = PatchInstaller.Install(owner, plan, _ => { }))
        {
            Assert.True(lease.IsActive);
            Assert.Equal(43, lease.Snapshot.Count);
            Assert.Equal(
                25,
                lease.Snapshot.Select(static entry => entry.Original).Distinct().Count()
            );
            Assert.Equal(
                plan.Capture().Sum(static target => target.Methods.Count()),
                lease.Snapshot.Count
            );
            Assert.All(
                lease.Snapshot,
                entry => Assert.True(entry.Effective, entry.Original.ToString())
            );
            foreach (var consumer in consumers)
            {
                Assert.Contains(
                    Harmony.GetPatchInfo(consumer).Prefixes,
                    patch =>
                        string.Equals(patch.owner, owner, StringComparison.Ordinal)
                        && patch.priority == Priority.First
                );
            }
        }

        foreach (var consumer in consumers)
        {
            Assert.DoesNotContain(owner, Harmony.GetPatchInfo(consumer)?.Owners.ToArray() ?? []);
        }
    }

    [Fact]
    public void RegisterClearTwoBoolOverloadClearsCheckoutTracking()
    {
        using var runtime = new DummyLodRuntime();
        MethodInfo inCheckout = AccessTools.DeclaredMethod(typeof(FigureRuntime), "InCheckout");
        MethodInfo clearFinalizer = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "Clear"
        );
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
            var product = FakeUnityObject.CreateLive<Product>();

            FigureRuntime.Checkout(register, [product]);
            Assert.True((bool)inCheckout.Invoke(null, [product])!);

            Assert.Null(clearFinalizer.Invoke(null, [register, null]));
            Assert.False((bool)inCheckout.Invoke(null, [product])!);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }

    [Fact]
    public void RegisterBeginPrefixWithNullBasketDoesNotThrowWhenRuntimeIsActive()
    {
        using var runtime = new DummyLodRuntime();
        MethodInfo checkoutStart = AccessTools.DeclaredMethod(
            typeof(FigureRestorationPatches),
            "CheckoutStart"
        );
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));

            Exception? error = Record.Exception(() => checkoutStart.Invoke(null, [register, null]));
            Assert.Null(error);
        }
        finally
        {
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductSetLookBareStickerSuppressionComposesInsideFigureRestorationBracket(
        bool foreignFirst
    )
    {
        using var scene = new CounterRuntimeHarness();
        using var runtime = new DummyLodRuntime();
        using var mutationSeam = InstallMutationSeam();
        using var compilation = new ManagedPatchCompilation(CustomItemsFixture.SetLook);
        using var bodySeam = InstallSetLookBodySeam();
        bool observedSticker = true;
        bool observedMutation = false;
        s_bareIds = ["custom.bare.item"];
        s_onSetLookBody = (product, withSticker) =>
        {
            observedSticker = withSticker;
            observedMutation = IsMutating(product);
        };
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            using var foreign = new ExactPatchScope("doujinshop.customitems");
            if (foreignFirst)
            {
                PatchBareSuppression(foreign);
            }

            using PatchLease local = CustomItemsFixture.InstallSetLook();
            if (!foreignFirst)
            {
                PatchBareSuppression(foreign);
            }

            var invoke = compilation.GetWrapper<Action<Product, int, bool, bool>>();
            Product bare = CreateProduct(scene, "custom.bare.item");
            Product regular = CreateProduct(scene, "custom.regular.item");

            invoke(bare, 0, false, true);
            Assert.False(observedSticker);
            Assert.True(observedMutation);
            Assert.False(IsMutating(bare));

            invoke(regular, 0, false, true);
            Assert.True(observedSticker);
            Assert.True(observedMutation);
            Assert.False(IsMutating(regular));

            local.Dispose();
            compilation.GetWrapper<Action<Product, int, bool, bool>>()(bare, 0, false, true);
            Assert.False(observedSticker);
            Assert.False(observedMutation);

            using PatchLease reinstalled = CustomItemsFixture.InstallSetLook();
            compilation.GetWrapper<Action<Product, int, bool, bool>>()(bare, 0, false, true);
            Assert.False(observedSticker);
            Assert.True(observedMutation);
            Assert.False(IsMutating(bare));
        }
        finally
        {
            s_bareIds = null;
            s_onSetLookBody = null;
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }

    private static ExactPatchScope InstallMutationSeam()
    {
        var seams = new ExactPatchScope("tests.visual-rendering.mutation-seam");
        seams.Patch(
            AccessTools.DeclaredMethod(typeof(FigureRuntime), nameof(FigureRuntime.BeginMutation)),
            transpiler: new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            )
        );
        return seams;
    }

    private static ExactPatchScope InstallSetLookBodySeam()
    {
        var seams = new ExactPatchScope("tests.visual-rendering.setlook-body");
        seams.Patch(
            CustomItemsFixture.SetLook,
            transpiler: new HarmonyMethod(
                typeof(FigureRestorationDispatchTests),
                nameof(ReplaceSetLookBody)
            )
            {
                priority = Priority.Last,
            }
        );
        return seams;
    }

    private static IEnumerable<CodeInstruction> ReplaceSetLookBody(
        IEnumerable<CodeInstruction> _
    ) =>
        [
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldarg_3),
            new(
                OpCodes.Call,
                AccessTools.DeclaredMethod(
                    typeof(FigureRestorationDispatchTests),
                    nameof(RecordSetLookBody)
                )
            ),
            new(OpCodes.Ret),
        ];

    private static void PatchBareSuppression(ExactPatchScope scope) =>
        scope.Patch(
            CustomItemsFixture.SetLook,
            prefix: new HarmonyMethod(
                typeof(FigureRestorationDispatchTests),
                nameof(SuppressBareSticker)
            )
        );

    private static HashSet<string>? s_bareIds;
    private static Action<Product, bool>? s_onSetLookBody;

    private static void SuppressBareSticker(Product __instance, ref bool withSticker)
    {
        if (
            withSticker
            && __instance.data != null
            && s_bareIds?.Contains(__instance.data.id) == true
        )
        {
            withSticker = false;
        }
    }

    private static void RecordSetLookBody(Product instance, bool withSticker) =>
        s_onSetLookBody?.Invoke(instance, withSticker);

    private static Product CreateProduct(CounterRuntimeHarness scene, string id)
    {
        (GameObject go, _) = scene.CreateGameObject();
        Product product = scene.AddComponent<Product>(go);
        var data = FakeUnityObject.CreateLive<ProductData>();
        data.id = id;
        product.data = data;
        return product;
    }

    private static bool IsMutating(Product product)
    {
        var mutations =
            (Dictionary<Product, int>)
                AccessTools.DeclaredField(typeof(FigureRuntime), "s_mutations").GetValue(null)!;
        return mutations.ContainsKey(product);
    }
}
