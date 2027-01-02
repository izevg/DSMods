using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using BepInEx.Configuration;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Hosting;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Verification;
using DojinshiShop.ModsBase.TestKit.Harmony;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Verification;
using HarmonyLib;
using Hshop;
using Hshop.Game;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CounterTapestryIntegrationTests
{
    [Fact]
    public void ProfileSelectsTheComposedZeroDayChecksInTheirExactOrder()
    {
        using var log = new ManualLogSource("Contract");
        using var baseHost = ModsBaseHost.Publish(log);
        Assert.True(
            ModsBaseHost.TryConnect(
                ZeroDayPlugin.Guid,
                PluginVersion.MinSdk,
                ZeroDayStartup.MaxSdk,
                out IModHost host,
                out string reason
            ),
            reason
        );
        using var connection = host;
        var suite = new ZeroDayVerificationSuite(host, []);
        using Stream profile = typeof(ZeroDayPlugin).Assembly.GetManifestResourceStream(
            "zero-day-release.json"
        )!;
        using JsonDocument json = JsonDocument.Parse(profile);
        JsonElement expected = json.RootElement.GetProperty("suites")[0];

        Assert.Equal(expected.GetProperty("modGuid").GetString(), suite.ModGuid);
        Assert.Equal(
            expected.GetProperty("checkIds").EnumerateArray().Select(id => id.GetString()),
            suite.Checks.Select(check => check.Id)
        );
    }

    [Theory]
    [InlineData(ProductFormat.Doujin)]
    [InlineData(ProductFormat.Manga)]
    [InlineData(ProductFormat.Figure)]
    [InlineData(ProductFormat.Tapestry)]
    public void ThicknessRetainsIncomingSizeBeforeAVisualLease(ProductFormat format)
    {
        float incoming = ProductFormats.Size(format).z;
        Assert.Equal(incoming, CounterTapestryThickness.BeginThickness(null!, incoming));
        Assert.Equal(incoming, CounterTapestryThickness.ScanThickness(incoming, null!));
    }

    [Fact]
    public void ComposedCheckoutModulesInstallCompatibleHandlersOnShippingRegister()
    {
        IReadOnlyList<IModModule> modules = ZeroDayModules.Create();
        var expectedTargets = new MethodBase[]
        {
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.Begin)),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.ScanOne)),
            AccessTools.DeclaredMethod(
                typeof(Register),
                nameof(Register.Clear),
                [typeof(bool), typeof(bool)]
            ),
            AccessTools.DeclaredMethod(typeof(Register), nameof(Register.UntameOnCounter)),
        };

        var (targets, patchInfo, catalog) = InstallModules(modules);

        Assert.Equal(7, targets.Count);
        Assert.True(
            modules.Single(static module => module is CounterTapestryModule).DefaultEnabled
        );
        Assert.True(expectedTargets.ToHashSet().SetEquals(targets["CounterTapestry"]));
        Assert.Empty(
            targets
                .Where(static pair =>
                    pair.Key is not ("CounterTapestry" or "CounterGoodsLayout" or "VisualRendering")
                )
                .SelectMany(static pair => pair.Value)
                .Intersect(expectedTargets)
        );
        var clear = AccessTools.DeclaredMethod(
            typeof(Register),
            nameof(Register.Clear),
            [typeof(bool), typeof(bool)]
        );
        AssertVisualRenderingRegisterOverlap(targets, patchInfo, expectedTargets, clear);
        Assert.Equal(
            new[] { "Apply", "Begin", "Clear", "Go", "ScanOne", "TargetPose", "Update" },
            targets["CounterGoodsLayout"]
                .Select(static method => method.Name)
                .Order(StringComparer.Ordinal)
        );
        Assert.All(
            new[] { expectedTargets[0], clear },
            target => Assert.Single(patchInfo[target].Postfixes, IsLayoutHandler)
        );
        Assert.Single(patchInfo[expectedTargets[0]].Prefixes, IsLayoutHandler);
        Assert.Single(patchInfo[expectedTargets[1]].Prefixes, IsLayoutHandler);
        Assert.Single(patchInfo[expectedTargets[1]].Finalizers, IsLayoutHandler);
        Assert.Single(patchInfo[clear].Prefixes, IsLayoutHandler);
        Assert.Single(patchInfo[expectedTargets[0]].Transpilers);
        Assert.Equal(2, patchInfo[expectedTargets[1]].Transpilers.Count);
        Assert.DoesNotContain(patchInfo[clear].Transpilers, IsLayoutHandler);
        Assert.Equal(143, targets.Values.Sum(static originals => originals.Length));
        Assert.Equal(
            196,
            patchInfo.Values.Sum(static patches =>
                patches
                    .Prefixes.Concat(patches.Postfixes)
                    .Concat(patches.Transpilers)
                    .Concat(patches.Finalizers)
                    .Concat(patches.ILManipulators)
                    .Count(static patch =>
                        patch.owner.StartsWith(ZeroDayPlugin.Guid + ".", StringComparison.Ordinal)
                    )
            )
        );
        Assert.Equal(133, targets.Values.SelectMany(static methods => methods).Distinct().Count());
        RequirePinnedCatalog(catalog);
    }

    private static void RequirePinnedCatalog(VerificationCatalog actual)
    {
        using Stream profile = typeof(ZeroDayPlugin).Assembly.GetManifestResourceStream(
            "zero-day-release.json"
        )!;
        using JsonDocument json = JsonDocument.Parse(profile);
        JsonElement expected = json.RootElement.GetProperty("suites")[0];
        Assert.Equal(
            expected.GetProperty("patchedMethods").GetInt32(),
            actual.MethodSignatures.Count
        );
        Assert.Equal(expected.GetProperty("ownerMethodPairs").GetInt32(), actual.OwnerMethodPairs);
        Assert.Equal(expected.GetProperty("registrations").GetInt32(), actual.Registrations);
        Assert.Equal(
            expected.GetProperty("registrationSha256").GetString(),
            actual.RegistrationSha256
        );
        Assert.Equal(
            expected.GetProperty("moduleIds").EnumerateArray().Select(id => id.GetString()),
            actual.ModuleIds
        );
        Assert.Equal(
            expected
                .GetProperty("methodSignatures")
                .EnumerateArray()
                .Select(method => method.GetString()),
            actual.MethodSignatures
        );
    }

    private static void AssertVisualRenderingRegisterOverlap(
        Dictionary<string, MethodBase[]> targets,
        Dictionary<MethodBase, Patches> patchInfo,
        MethodBase[] expectedTargets,
        MethodBase clear
    )
    {
        MethodBase[] shared = [expectedTargets[0], clear];
        Assert.True(
            shared.ToHashSet().SetEquals(targets["VisualRendering"].Intersect(expectedTargets))
        );
        Assert.All(
            shared,
            target =>
            {
                Assert.Single(patchInfo[target].Prefixes, IsVisualRenderingFirstHandler);
                Assert.Single(patchInfo[target].Finalizers, IsVisualRenderingHandler);
                Assert.DoesNotContain(patchInfo[target].Transpilers, IsVisualRenderingHandler);
            }
        );
    }

    private static bool IsLayoutHandler(Patch patch) =>
        string.Equals(
            patch.owner,
            "com.dojinshishop.zeroday.countergoodslayout",
            StringComparison.Ordinal
        );

    private static bool IsVisualRenderingHandler(Patch patch) =>
        string.Equals(
            patch.owner,
            "com.dojinshishop.zeroday.visualrendering",
            StringComparison.Ordinal
        );

    private static bool IsVisualRenderingFirstHandler(Patch patch) =>
        IsVisualRenderingHandler(patch) && patch.priority == Priority.First;

    private static (
        Dictionary<string, MethodBase[]> Targets,
        Dictionary<MethodBase, Patches> PatchInfo,
        VerificationCatalog Catalog
    ) InstallModules(IReadOnlyList<IModModule> modules)
    {
        var config = new ConfigFile(
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cfg"),
            saveOnInit: false
        )
        {
            SaveOnConfigSet = false,
        };
        var instances = new Stack<PatchLease>(modules.Count);
        var targets = new Dictionary<string, MethodBase[]>(StringComparer.Ordinal);
        using var compilation = new ManagedPatchCompilation();
        Func<int> originalMemoryReader = CardArtPatch.ReadSystemMemoryMiB;
        ConfigEntry<float>? originalIdleSeconds = CardArtPatch.ConfiguredIdleSeconds;
        ConfigEntry<float>? originalQuietSeconds = StockRebuildPatch.QuietSeconds;
        try
        {
            CardArtPatch.ReadSystemMemoryMiB = static () => 32 * 1024;
            foreach (IModModule module in modules)
            {
                string owner = PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id);
                module.Bind(new BepInExModConfig(config));
                PatchLease lease = PatchInstaller.Install(
                    owner,
                    module.CreatePatchPlan(),
                    module.Activate
                );
                instances.Push(lease);
                targets.Add(
                    module.Id,
                    lease.Snapshot.Select(static patch => patch.Original).Distinct().ToArray()
                );
            }
            return (
                targets,
                targets
                    .Values.SelectMany(static methods => methods)
                    .Distinct()
                    .ToDictionary(static target => target, Harmony.GetPatchInfo),
                RegistrationCatalog.Capture(
                    ZeroDayPlugin.Guid,
                    modules.Select(module => module.Id),
                    targets.Keys,
                    0
                )
            );
        }
        finally
        {
            foreach (PatchLease lease in instances)
            {
                lease.Dispose();
            }
            CardArtPatch.ReadSystemMemoryMiB = originalMemoryReader;
            CardArtPatch.ConfiguredIdleSeconds = originalIdleSeconds;
            StockRebuildPatch.QuietSeconds = originalQuietSeconds;
        }
    }
}
