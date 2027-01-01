using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Isolation;
using Xunit;
using static DojinshiShop.ModsBase.Domain.Tests.Isolation.SaveDirPolicyFixtures;

namespace DojinshiShop.ModsBase.Domain.Tests.Isolation;

public sealed class SaveDirShapeTests
{
    [Fact]
    public void RejectsPopulatedOrUnmarkedDirectoryUnderTempRoot()
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.SetDisposableState(ValidProtonSmokeDir, DisposableDirectoryState.NotFresh);

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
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
    public void RejectsNonTempRootOrWrongPrefixDirectory()
    {
        const string wrongPrefix = @"Z:\tmp\other-dir";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(
            wrongPrefix,
            new PathIdentity(20, 0, 777, "/tmp/other-dir"),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            wrongPrefix,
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
    public void AcceptsVerifiedFreshDisposableProtonTempDirectory()
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            resolver,
            out string normalized,
            out string error
        );

        Assert.True(valid, error);
        Assert.Equal(ValidProtonSmokeDir, normalized);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void AcceptsVerifiedFreshDisposablePosixTempDirectoryWhenPersistentIsPosix()
    {
        const string posixPersistent =
            "/home/user/.config/unity3d/Yonekodo Works/Doujin Shop Simulator";
        const string posixSmoke = "/tmp/dojinshi-smoke-save.xyz789";

        FakePathIdentityResolver resolver = CreatePosixResolver(posixPersistent);
        resolver.AddNode(
            posixSmoke,
            new PathIdentity(1, 0, 3, posixSmoke),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            posixSmoke,
            posixPersistent,
            resolver,
            out string normalized,
            out string error
        );

        Assert.True(valid, error);
        Assert.Equal(posixSmoke, normalized);
        Assert.Equal(string.Empty, error);
    }
}
