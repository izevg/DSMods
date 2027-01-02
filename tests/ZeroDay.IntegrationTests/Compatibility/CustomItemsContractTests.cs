using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.UI.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
[Trait("Lane", "CustomItemsReal")]
public sealed class CustomItemsContractTests
{
    [Fact]
    public void FurnitureRefreshWithOnlyTheLockedProviderNormalizesTheCustomSection() =>
        RunFurnitureRefresh(0);

    [Fact]
    public void FurnitureRefreshWithProviderFirstReusesTheLocalSignature() =>
        RunFurnitureRefresh(1);

    [Fact]
    public void FurnitureRefreshWithZeroDayFirstReusesTheLocalSignature() => RunFurnitureRefresh(2);

    [Fact]
    public void ProductSetLookWithLockedProviderSuppressesBareStickerInsideFigureRestorationBracket()
    {
        string path = CustomItemsFixture.RequireLockedPath();
        CustomItemsFixture.Contract locked = CustomItemsFixture.ReadLock();
        Assembly assembly = CustomItemsFixture.LoadChecked(path, locked);
        Type titles = assembly.GetType(locked.LookOverlap.ProviderType, throwOnError: true)!;
        MethodInfo beforeLook = CustomItemsFixture.CheckedLookCallback(
            titles,
            locked.LookOverlap.Prefix
        );
        var bare = (HashSet<string>)AccessTools.DeclaredField(titles, "Bare").GetValue(null)!;
        const string bareId = "custom.bare.contract";
        const string regularId = "custom.regular.contract";
        bool hadBare = bare.Contains(bareId);
        bare.Add(bareId);
        try
        {
            foreach (bool foreignFirst in new[] { false, true })
            {
                VerifyRealSetLookOrder(locked.Guid, beforeLook, bareId, regularId, foreignFirst);
            }
        }
        finally
        {
            if (!hadBare)
            {
                bare.Remove(bareId);
            }
        }
    }

    private sealed class StubLodRuntime : IAsyncMeshLodRuntime
    {
        public bool HasActiveReadback => false;

        public PortResult<long> TrySubmit(MeshLodRequest request) => new(PortStatus.Busy, 0);

        public void Pump(int frame) { }

        public void Cancel(long ticket) { }

        public void Dispose() { }
    }

    private static void VerifyRealSetLookOrder(
        string providerGuid,
        MethodInfo beforeLook,
        string bareId,
        string regularId,
        bool foreignFirst
    )
    {
        using var scene = new CounterRuntimeHarness();
        using var runtime = new StubLodRuntime();
        using var mutationSeam = new ExactPatchScope("tests.customitems.mutation-seam");
        mutationSeam.Patch(
            AccessTools.DeclaredMethod(typeof(FigureRuntime), nameof(FigureRuntime.BeginMutation)),
            transpiler: new HarmonyMethod(
                typeof(CounterRuntimeHarness),
                nameof(CounterRuntimeHarness.ReplaceUnityCalls)
            )
        );
        using var compilation = new ManagedPatchCompilation(CustomItemsFixture.SetLook);
        using var seams = new ExactPatchScope("tests.customitems.setlook-seams");
        bool observedSticker = false;
        bool observedMutation = false;
        s_onSetLookBody = (product, withSticker) =>
        {
            observedSticker = withSticker;
            observedMutation = IsProductUnderFigureMutation(product);
        };
        try
        {
            FigureRuntime.UseRuntimeForTest(runtime);
            seams.Patch(
                CustomItemsFixture.SetLook,
                transpiler: new HarmonyMethod(
                    typeof(CustomItemsContractTests),
                    nameof(ReplaceSetLookBody)
                )
                {
                    priority = Priority.Last,
                }
            );
            using IDisposable? first = foreignFirst
                ? InstallRealLookProvider(providerGuid, beforeLook)
                : null;
            using IDisposable local = CustomItemsFixture.InstallSetLook();
            using IDisposable? second = foreignFirst
                ? null
                : InstallRealLookProvider(providerGuid, beforeLook);

            var invoke = compilation.GetWrapper<Action<Product, int, bool, bool>>();

            Product bareProduct = CreateProduct(scene, bareId);
            invoke(bareProduct, 0, false, true);
            Assert.False(observedSticker);
            Assert.True(observedMutation);
            Assert.False(IsProductUnderFigureMutation(bareProduct));

            Product regularProduct = CreateProduct(scene, regularId);
            invoke(regularProduct, 0, false, true);
            Assert.True(observedSticker);
            Assert.True(observedMutation);
            Assert.False(IsProductUnderFigureMutation(regularProduct));
        }
        finally
        {
            s_onSetLookBody = null;
            FigureRuntime.UseRuntimeForTest(null);
            FigureRuntime.Reset();
        }
    }

    private static ExactPatchScope InstallRealLookProvider(
        string providerGuid,
        MethodInfo beforeLook
    )
    {
        var scope = new ExactPatchScope(providerGuid);
        scope.Patch(CustomItemsFixture.SetLook, prefix: new HarmonyMethod(beforeLook));
        return scope;
    }

    private static Product CreateProduct(CounterRuntimeHarness scene, string id)
    {
        (GameObject go, _) = scene.CreateGameObject();
        Product product = scene.AddComponent<Product>(go);
        var data = FakeUnityObject.CreateLive<ProductData>();
        data.id = id;
        product.data = data;
        return product;
    }

    private static bool IsProductUnderFigureMutation(Product product)
    {
        var mutations =
            (Dictionary<Product, int>)
                AccessTools.DeclaredField(typeof(FigureRuntime), "s_mutations").GetValue(null)!;
        return mutations.ContainsKey(product);
    }

    private static Action<Product, bool>? s_onSetLookBody;

    private static IEnumerable<CodeInstruction> ReplaceSetLookBody(
        IEnumerable<CodeInstruction> _
    ) =>
        [
            new(OpCodes.Ldarg_0),
            new(OpCodes.Ldarg_3),
            new(
                OpCodes.Call,
                AccessTools.DeclaredMethod(
                    typeof(CustomItemsContractTests),
                    nameof(RecordSetLookBody)
                )
            ),
            new(OpCodes.Ret),
        ];

    private static void RecordSetLookBody(Product instance, bool withSticker) =>
        s_onSetLookBody?.Invoke(instance, withSticker);

    private static void RunFurnitureRefresh(int order)
    {
        string path = CustomItemsFixture.RequireLockedPath();
        CustomItemsFixture.Contract locked = CustomItemsFixture.ReadLock();
        Type provider = CustomItemsFixture
            .LoadChecked(path, locked)
            .GetType(locked.Overlap.ProviderType, throwOnError: true)!;
        using var journey = new FurnitureRefreshJourney();
        journey.RunRealProviderOrder(order, locked, provider);
    }

    [Fact]
    public void LockedProviderAndShippingFurnitureOverlapMatchTheRegistrationContract()
    {
        string path = CustomItemsFixture.RequireLockedPath();
        CustomItemsFixture.Contract locked = CustomItemsFixture.ReadLock();
        Assert.Equal(CustomItemsFixture.Refresh.DeclaringType!.FullName, locked.Overlap.Type);
        Assert.Equal(CustomItemsFixture.Refresh.Name, locked.Overlap.Method);
        Assert.Equal(CustomItemsFixture.SetLook.DeclaringType!.FullName, locked.LookOverlap.Type);
        Assert.Equal(CustomItemsFixture.SetLook.Name, locked.LookOverlap.Method);
        Assert.Equal(typeof(DepthPcScreen).Module.ModuleVersionId, locked.ShippingDepthUiMvid);
        Assert.Equal(4771, locked.SyntheticScreen);
        Assert.Equal("27641592", locked.TargetBuild);
        Assert.Equal(32, Convert.FromHexString(locked.Sha256).Length);

        using var compilation = new ManagedPatchCompilation();
        using var local = CustomItemsFixture.InstallFurniture();
        Assert.Single(
            local.Snapshot,
            entry =>
                entry.Original.Equals(CustomItemsFixture.Refresh)
                && entry.Kind == HarmonyPatchType.Transpiler
                && entry.Effective
        );
        using var localLook = CustomItemsFixture.InstallSetLook();
        Assert.Single(
            localLook.Snapshot,
            entry =>
                entry.Original.Equals(CustomItemsFixture.SetLook)
                && entry.Kind == HarmonyPatchType.Prefix
                && entry.Effective
        );
        Assert.Single(
            localLook.Snapshot,
            entry =>
                entry.Original.Equals(CustomItemsFixture.SetLook)
                && entry.Kind == HarmonyPatchType.Finalizer
                && entry.Effective
        );

        Assembly assembly = CustomItemsFixture.LoadChecked(path, locked);
        Type provider = assembly.GetType(locked.Overlap.ProviderType, throwOnError: true)!;
        Type titles = assembly.GetType(locked.LookOverlap.ProviderType, throwOnError: true)!;
        Type maker = assembly.GetType("CustomItems.Maker.MakerApp", throwOnError: true)!;
        object? screen = AccessTools.DeclaredField(maker, "Screen").GetRawConstantValue();
        Assert.Equal(
            locked.SyntheticScreen,
            Convert.ToInt32(screen, System.Globalization.CultureInfo.InvariantCulture)
        );
        CustomItemsFixture.AssertInstallerNamesTarget(path, locked.Overlap);
        CustomItemsFixture.CheckedCallback(provider, locked.Overlap.Prefix, typeof(bool));
        CustomItemsFixture.CheckedCallback(provider, locked.Overlap.Postfix!, typeof(void));
        CustomItemsFixture.AssertInstallerNamesTarget(path, locked.LookOverlap);
        CustomItemsFixture.CheckedLookCallback(titles, locked.LookOverlap.Prefix);

        Assert.True(
            FigureProviderCheck.MatchesApprovedProvider(Version.Parse(locked.Version), path)
        );
        Assert.False(FigureProviderCheck.MatchesApprovedProvider(new Version(1, 14, 1), path));
        Assert.False(FigureProviderCheck.MatchesApprovedProvider(new Version(1, 15, 1), path));
    }
}
