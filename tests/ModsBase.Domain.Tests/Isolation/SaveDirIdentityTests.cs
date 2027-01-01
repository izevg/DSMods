using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Isolation;
using Xunit;
using static DojinshiShop.ModsBase.Domain.Tests.Isolation.SaveDirPolicyFixtures;

namespace DojinshiShop.ModsBase.Domain.Tests.Isolation;

public sealed class SaveDirIdentityTests
{
    [Fact]
    public void RejectsProtonZDriveAliasOfPlayerPersistentDirectory()
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.SetDisposableState(ProtonAliasSaveDir, DisposableDirectoryState.FreshDisposable);

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ProtonAliasSaveDir,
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
    public void RejectsProtonZDriveAliasOfPlayerPersistentChildEvenUnderMatchingTempRoot()
    {
        const string aliasChild = ProtonAliasSaveDir + @"\dojinshi-smoke-save.evil";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddTempRoot(ProtonAliasSaveDir);
        resolver.AddNode(
            aliasChild,
            new PathIdentity(
                10,
                0,
                999,
                "/home/player/.../drive_c/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator/dojinshi-smoke-save.evil"
            ),
            DisposableDirectoryState.FreshDisposable
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            aliasChild,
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
    public void RejectsSymlinkUnderTempRootPointingToPlayerDirectory()
    {
        const string symlinkDir = @"Z:\tmp\dojinshi-smoke-save.symlink";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(
            symlinkDir,
            new PathIdentity(
                10,
                0,
                500,
                "/home/player/.local/share/Steam/steamapps/compatdata/5538640/pfx/drive_c/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator"
            ),
            DisposableDirectoryState.FreshDisposable,
            isSymlink: true
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            symlinkDir,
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
    public void RejectsIdenticalPhysicalFileIdsWithDifferentCanonicalPaths()
    {
        const string aliasUnderTemp = @"Z:\tmp\dojinshi-smoke-save.bindmount";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(
            aliasUnderTemp,
            new PathIdentity(10, 0, 500, @"Z:\tmp\dojinshi-smoke-save.bindmount"),
            DisposableDirectoryState.FreshDisposable,
            isSymlink: false
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            aliasUnderTemp,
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
    public void RejectsDifferentPhysicalFileIdsWithIdenticalCanonicalPaths()
    {
        const string aliasUnderTemp = @"Z:\tmp\dojinshi-smoke-save.canonical-alias";
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(
            aliasUnderTemp,
            new PathIdentity(
                20,
                0,
                888,
                "/home/player/.local/share/Steam/steamapps/compatdata/5538640/pfx/drive_c/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator"
            ),
            DisposableDirectoryState.FreshDisposable,
            isSymlink: false
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            aliasUnderTemp,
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
    public void RejectsUnresolvedCandidateOrPersistentIdentityFailClosed()
    {
        FakePathIdentityResolver missingCandidateId = CreateProtonResolver();
        missingCandidateId.FailIdentityFor(ValidProtonSmokeDir);

        bool candidateValid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            missingCandidateId,
            out _,
            out string candidateErr
        );

        Assert.False(candidateValid);
        Assert.NotEmpty(candidateErr);

        FakePathIdentityResolver missingPersistentId = CreateProtonResolver();
        missingPersistentId.FailIdentityFor(PlayerSaveDir);

        bool persistentValid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            missingPersistentId,
            out _,
            out string persistentErr
        );

        Assert.False(persistentValid);
        Assert.NotEmpty(persistentErr);
    }

    [Fact]
    public void RejectsVolumeSerialOnlyIdentityWithoutFileIndexFailClosed()
    {
        PathIdentity volumeOnly = new(volumeId: 42, fileIdHigh: 0, fileIdLow: 0, "/tmp/volonly");
        Assert.False(volumeOnly.HasFileId);

        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.AddNode(ValidProtonSmokeDir, volumeOnly, DisposableDirectoryState.FreshDisposable);

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            resolver,
            out _,
            out string error
        );

        Assert.False(valid);
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(PathProbeKind.Indeterminate)]
    [InlineData(PathProbeKind.NotDirectory)]
    public void RejectsIndeterminateOrNonDirectoryPersistentPathFailClosed(PathProbeKind probeKind)
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.SetPathProbeOverride(PlayerSaveDir, probeKind);

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            resolver,
            out _,
            out string error
        );

        Assert.False(valid);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void RejectsIndeterminateLinkProbeUnderTempRootFailClosed()
    {
        FakePathIdentityResolver resolver = CreateProtonResolver();
        resolver.SetLinkProbeOverride(ValidProtonSmokeDir, LinkProbeKind.Indeterminate);

        bool valid = SmokeSaveDirPolicy.TryValidate(
            ValidProtonSmokeDir,
            PlayerSaveDir,
            resolver,
            out _,
            out string error
        );

        Assert.False(valid);
        Assert.NotEmpty(error);
    }
}
