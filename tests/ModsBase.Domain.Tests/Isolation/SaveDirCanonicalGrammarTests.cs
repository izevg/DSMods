using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Isolation;
using Xunit;
using static DojinshiShop.ModsBase.Domain.Tests.Isolation.SaveDirPolicyFixtures;

namespace DojinshiShop.ModsBase.Domain.Tests.Isolation;

public sealed class SaveDirCanonicalGrammarTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative/save/dir")]
    [InlineData(@"C:relative\dojinshi-smoke-save.abc123")]
    [InlineData(@"\users\steamuser\AppData\LocalLow\Yonekodo Works\Doujin Shop Simulator")]
    [InlineData(@"\relativeOnThisDrive")]
    [InlineData(@"\tmp\dojinshi-smoke-save.abc123")]
    [InlineData("/tmp/dojinshi-smoke-save.abc123")]
    [InlineData(@"\\server\share\dojinshi-smoke-save.abc123")]
    [InlineData(@"Z:\tmp\..\tmp\dojinshi-smoke-save.abc123")]
    [InlineData(@"Z:\")]
    [InlineData(@"C:\users\steamuser\AppData\LocalLow\Yonekodo Works\Doujin Shop Simulator")]
    [InlineData(@"c:/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator/")]
    [InlineData(@"C:\users\steamuser\AppData\LocalLow\Yonekodo Works\Doujin Shop Simulator\nested")]
    public void RejectsMissingRelativeDriveRelativeTraversalOrLiteralPlayerPath(string? requested)
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();

        bool valid = SmokeSaveDirPolicy.TryValidate(
            requested,
            PlayerSaveDir,
            resolver,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(@"Z:\tmp\dojinshi-smoke-save.r4.json")]
    [InlineData(@"Z:\tmp\dojinshi-smoke-save.r4.JSON")]
    [InlineData(@"Z:\tmp\parent.json\dojinshi-smoke-save.abc123")]
    [InlineData(@"Z:\tmp\parent.JsOn\dojinshi-smoke-save.abc123")]
    public void RejectsDotJsonAnywhereInCandidatePath(string requested)
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(@"Z:\tmp\parent.json", new PathIdentity(20, 0, 701, "/tmp/parent.json"));
        resolver.AddNode(
            requested,
            new PathIdentity(20, 0, 702, "/tmp/clean-canonical"),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            requested,
            PlayerSaveDir,
            resolver,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void RejectsDotJsonInResolvedCanonicalPath()
    {
        const string candidate = @"Z:\tmp\dojinshi-smoke-save.canoncheck";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(
            candidate,
            new PathIdentity(20, 0, 703, "/tmp/dir.json/dojinshi-smoke-save.canoncheck"),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            candidate,
            PlayerSaveDir,
            resolver,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void RejectsPosixCandidateContainingBackslash()
    {
        const string posixPersistent =
            "/home/user/.config/unity3d/Yonekodo Works/Doujin Shop Simulator";
        const string posixWithBackslash = @"/tmp/alias\child/dojinshi-smoke-save.xyz789";

        FakePathIdentityResolver resolver = CreatePosixResolver(posixPersistent);
        resolver.AddNode(@"/tmp/alias\child", new PathIdentity(1, 0, 50, @"/tmp/alias\child"));
        resolver.AddNode(
            posixWithBackslash,
            new PathIdentity(1, 0, 51, posixWithBackslash),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            posixWithBackslash,
            posixPersistent,
            resolver,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void RejectsEmptyPersistentDataPathFailClosed()
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            string.Empty,
            resolver,
            out _,
            out string error
        );

        Assert.False(valid);
        Assert.NotEmpty(error);
    }
}
