using System;
using System.Reflection;
using DojinshiShop.ModsBase.TestKit.Harmony;
using HarmonyLib;
using Hshop.UI.Depth;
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

        Assembly assembly = CustomItemsFixture.LoadChecked(path, locked);
        Type provider = assembly.GetType(locked.Overlap.ProviderType, throwOnError: true)!;
        Type maker = assembly.GetType("CustomItems.Maker.MakerApp", throwOnError: true)!;
        object? screen = AccessTools.DeclaredField(maker, "Screen").GetRawConstantValue();
        Assert.Equal(
            locked.SyntheticScreen,
            Convert.ToInt32(screen, System.Globalization.CultureInfo.InvariantCulture)
        );
        CustomItemsFixture.AssertInstallerNamesTarget(path, locked.Overlap);
        CustomItemsFixture.CheckedCallback(provider, locked.Overlap.Prefix, typeof(bool));
        CustomItemsFixture.CheckedCallback(provider, locked.Overlap.Postfix, typeof(void));
    }
}
