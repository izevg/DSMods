using System;
using System.IO;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Isolation;
using DojinshiShop.ModsBase.Runtime.Isolation;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Game.Gacha;
using Hshop.UI.ViewModels;
using Xunit;
using static DojinshiShop.ModsBase.IntegrationTests.Isolation.SmokeSaveDirFixture;

namespace DojinshiShop.ModsBase.IntegrationTests.Isolation;

[Collection("SmokeSaveDirIntegration")]
public sealed class ShippingSaveSidecarTests : IDisposable
{
    private readonly SmokeSaveDirFixture _paths = new();

    public void Dispose() => _paths.Dispose();

    [Fact]
    public void OsResolverAcceptsFreshDisposableTempDirectoryAndKeepsAllFourShippingPathForInside()
    {
        bool valid = SmokeSaveDirPolicy.TryValidate(
            _paths.FreshDisposableDir,
            _paths.FakePlayerDir,
            OsPathIdentityResolver.Instance,
            out string normalized,
            out string error
        );

        Assert.True(valid, error);
        Assert.Equal(_paths.FreshDisposableDir, normalized);
        Assert.Equal(string.Empty, error);

        string? previousDir = SaveSystem.Dir;
        string? previousProfile = HsProfile.Dir;
        try
        {
            SaveSystem.Dir = normalized;
            HsProfile.Dir = normalized;
            string mainPath = SaveSystem.PathFor("main");
            string depthPath = DepthSaves.PathFor("main");
            string cleanPath = CleanSystem.PathFor("main");
            string gachaPath = GachaSystem.PathFor("main");
            string profilePath = HsProfile.PathNow;

            Assert.Equal(normalized, Path.GetDirectoryName(mainPath));
            Assert.Equal(normalized, Path.GetDirectoryName(depthPath));
            Assert.Equal(normalized, Path.GetDirectoryName(cleanPath));
            Assert.Equal(normalized, Path.GetDirectoryName(gachaPath));
            Assert.Equal(normalized, Path.GetDirectoryName(profilePath));
            Assert.Equal("hshop_main.json", Path.GetFileName(mainPath));
            Assert.Equal("hshop_main.depth.json", Path.GetFileName(depthPath));
            Assert.Equal("hshop_main.clean.json", Path.GetFileName(cleanPath));
            Assert.Equal("hshop_main.gacha.json", Path.GetFileName(gachaPath));
        }
        finally
        {
            SaveSystem.Dir = previousDir;
            HsProfile.Dir = previousProfile;
        }
    }

    [Fact]
    public void OsResolverRejectsFreshLeafContainingDotJsonThatWouldEscapeShippingSidecars()
    {
        string jsonLeaf = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "r4." + ShortId() + ".json"
        );
        Directory.CreateDirectory(jsonLeaf);
        WriteMarker(jsonLeaf);
        string? previousDir = SaveSystem.Dir;
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                jsonLeaf,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);

            // Confirm why .json in leaf is dangerous under shipping sidecar builders.
            SaveSystem.Dir = jsonLeaf;
            Assert.NotEqual(jsonLeaf, Path.GetDirectoryName(DepthSaves.PathFor("main")));
            Assert.NotEqual(jsonLeaf, Path.GetDirectoryName(CleanSystem.PathFor("main")));
            Assert.NotEqual(jsonLeaf, Path.GetDirectoryName(GachaSystem.PathFor("main")));
        }
        finally
        {
            SaveSystem.Dir = previousDir;
            TryDeleteDirectory(jsonLeaf);
        }
    }

    [Fact]
    public void OsResolverRejectsFreshDirectoryUnderAncestorContainingDotJson()
    {
        string jsonAncestor = Path.Combine(
            Path.GetTempPath(),
            "dojinshi-anc-" + ShortId() + ".json"
        );
        string nestedLeaf = Path.Combine(
            jsonAncestor,
            SmokeSaveDirPolicy.DisposableDirPrefix + "nested"
        );
        Directory.CreateDirectory(nestedLeaf);
        WriteMarker(nestedLeaf);
        string? previousDir = SaveSystem.Dir;
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                nestedLeaf,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);

            SaveSystem.Dir = nestedLeaf;
            Assert.NotEqual(nestedLeaf, Path.GetDirectoryName(DepthSaves.PathFor("main")));
            Assert.NotEqual(nestedLeaf, Path.GetDirectoryName(CleanSystem.PathFor("main")));
            Assert.NotEqual(nestedLeaf, Path.GetDirectoryName(GachaSystem.PathFor("main")));
        }
        finally
        {
            SaveSystem.Dir = previousDir;
            TryDeleteDirectory(jsonAncestor);
        }
    }
}
