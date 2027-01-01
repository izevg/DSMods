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
public sealed class OsSaveDirIdentityTests : IDisposable
{
    private readonly SmokeSaveDirFixture _paths = new();

    public void Dispose() => _paths.Dispose();

    [Fact]
    public void OsResolverRejectsPosixBackslashTwoTreeAliasToPlayerChild()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string baseDir = Path.Combine(Path.GetTempPath(), "dojinshi-bs-" + ShortId());
        string normalLeaf = Path.Combine(
            baseDir,
            "alias",
            "child",
            SmokeSaveDirPolicy.DisposableDirPrefix + "leaf"
        );
        string playerLeaf = Path.Combine(
            _paths.FakePlayerChild,
            SmokeSaveDirPolicy.DisposableDirPrefix + "leaf"
        );
        string backslashLink = Path.Combine(baseDir, @"alias\child");
        string candidateThroughBackslash = Path.Combine(
            backslashLink,
            SmokeSaveDirPolicy.DisposableDirPrefix + "leaf"
        );

        Directory.CreateDirectory(normalLeaf);
        Directory.CreateDirectory(playerLeaf);
        WriteMarker(playerLeaf);
        File.CreateSymbolicLink(backslashLink, _paths.FakePlayerChild);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                candidateThroughBackslash,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteLinkOrDir(backslashLink);
            TryDeleteDirectory(baseDir);
        }
    }

    [Fact]
    public void OsResolverRejectsRealLeafSymlinkToUnrelatedValidTempDirectory()
    {
        string unrelatedTarget = Path.Combine(
            Path.GetTempPath(),
            "dojinshi-unrelated-target." + ShortId()
        );
        string leafLink = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "leaf-link." + ShortId()
        );
        Directory.CreateDirectory(unrelatedTarget);
        WriteMarker(unrelatedTarget);
        File.CreateSymbolicLink(leafLink, unrelatedTarget);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                leafLink,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteLinkOrDir(leafLink);
            TryDeleteDirectory(unrelatedTarget);
        }
    }

    [Fact]
    public void OsResolverRejectsRealAncestorSymlinkToUnrelatedValidTempParent()
    {
        string unrelatedParent = Path.Combine(
            Path.GetTempPath(),
            "dojinshi-unrelated-parent." + ShortId()
        );
        string realLeaf = Path.Combine(
            unrelatedParent,
            SmokeSaveDirPolicy.DisposableDirPrefix + "inner"
        );
        string parentLink = Path.Combine(Path.GetTempPath(), "dojinshi-parent-link." + ShortId());
        string candidateViaLink = Path.Combine(
            parentLink,
            SmokeSaveDirPolicy.DisposableDirPrefix + "inner"
        );

        Directory.CreateDirectory(realLeaf);
        WriteMarker(realLeaf);
        File.CreateSymbolicLink(parentLink, unrelatedParent);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                candidateViaLink,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteLinkOrDir(parentLink);
            TryDeleteDirectory(unrelatedParent);
        }
    }

    [Fact]
    public void OsResolverRejectsRealSymlinkToPlayerPersistentDirectory()
    {
        string symlinkDir = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "sym." + ShortId()
        );
        File.CreateSymbolicLink(symlinkDir, _paths.FakePlayerDir);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                symlinkDir,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteLinkOrDir(symlinkDir);
        }
    }

    [Fact]
    public void OsResolverRejectsRealSymlinkToChildOfPlayerPersistentDirectory()
    {
        WriteMarker(_paths.FakePlayerChild);
        string symlinkDir = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "symc." + ShortId()
        );
        File.CreateSymbolicLink(symlinkDir, _paths.FakePlayerChild);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                symlinkDir,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteLinkOrDir(symlinkDir);
        }
    }

    [Fact]
    public void OsResolverRejectsFifoNamedPipeMarkerWithoutBlocking()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string fifoDir = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "fifo." + ShortId()
        );
        string fifoMarker = Path.Combine(fifoDir, SmokeSaveDirPolicy.DisposableMarkerFileName);
        Directory.CreateDirectory(fifoDir);
        int rc = NativePosixTestMethods.Mkfifo(fifoMarker, 0x180u);
        Assert.Equal(0, rc);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                fifoDir,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteDirectory(fifoDir);
        }
    }

    [Fact]
    public void OsResolverRejectsRegularFileSymlinkMarkerToOtherScratchFile()
    {
        string externalMarker = Path.Combine(_paths.SandboxRoot, "external-marker.txt");
        File.WriteAllText(externalMarker, "dojinshi-smoke-disposable-v1\n");

        string symMarkerDir = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "symmarker." + ShortId()
        );
        string symMarkerPath = Path.Combine(
            symMarkerDir,
            SmokeSaveDirPolicy.DisposableMarkerFileName
        );
        Directory.CreateDirectory(symMarkerDir);
        File.CreateSymbolicLink(symMarkerPath, externalMarker);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                symMarkerDir,
                _paths.FakePlayerDir,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            TryDeleteDirectory(symMarkerDir);
        }
    }

    [Fact]
    public void OsResolverRejectsInaccessiblePersistentParentFailClosed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string lockedParent = Path.Combine(_paths.SandboxRoot, "locked-" + ShortId());
        string hiddenChild = Path.Combine(lockedParent, "player");
        Directory.CreateDirectory(hiddenChild);
        File.SetUnixFileMode(lockedParent, UnixFileMode.None);
        try
        {
            bool valid = SmokeSaveDirPolicy.TryValidate(
                _paths.FreshDisposableDir,
                hiddenChild,
                OsPathIdentityResolver.Instance,
                out string normalized,
                out string error
            );

            Assert.False(valid);
            Assert.Equal(string.Empty, normalized);
            Assert.NotEmpty(error);
        }
        finally
        {
            File.SetUnixFileMode(
                lockedParent,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
    }

    [Fact]
    public void OsResolverRejectsDanglingSymlinkPersistentPathFailClosed()
    {
        string dangling = Path.Combine(_paths.SandboxRoot, "dangling-" + ShortId());
        string nonexistentTarget = Path.Combine(_paths.SandboxRoot, "missing-" + ShortId());
        File.CreateSymbolicLink(dangling, nonexistentTarget);
        try
        {
            bool directValid = SmokeSaveDirPolicy.TryValidate(
                _paths.FreshDisposableDir,
                dangling,
                OsPathIdentityResolver.Instance,
                out _,
                out string directError
            );
            bool descendantValid = SmokeSaveDirPolicy.TryValidate(
                _paths.FreshDisposableDir,
                Path.Combine(dangling, "child"),
                OsPathIdentityResolver.Instance,
                out _,
                out string descendantError
            );

            Assert.False(directValid);
            Assert.NotEmpty(directError);
            Assert.False(descendantValid);
            Assert.NotEmpty(descendantError);
        }
        finally
        {
            TryDeleteLinkOrDir(dangling);
        }
    }

    [Fact]
    public void OsResolverRejectsSymlinkLoopPersistentPathFailClosed()
    {
        string loopA = Path.Combine(_paths.SandboxRoot, "loop-a-" + ShortId());
        string loopB = Path.Combine(_paths.SandboxRoot, "loop-b-" + ShortId());
        File.CreateSymbolicLink(loopA, loopB);
        File.CreateSymbolicLink(loopB, loopA);
        try
        {
            bool directValid = SmokeSaveDirPolicy.TryValidate(
                _paths.FreshDisposableDir,
                loopA,
                OsPathIdentityResolver.Instance,
                out _,
                out string directError
            );
            bool descendantValid = SmokeSaveDirPolicy.TryValidate(
                _paths.FreshDisposableDir,
                Path.Combine(loopA, "child"),
                OsPathIdentityResolver.Instance,
                out _,
                out string descendantError
            );

            Assert.False(directValid);
            Assert.NotEmpty(directError);
            Assert.False(descendantValid);
            Assert.NotEmpty(descendantError);
        }
        finally
        {
            TryDeleteLinkOrDir(loopA);
            TryDeleteLinkOrDir(loopB);
        }
    }

    [Fact]
    public void OsResolverRejectsRegularFileAsPersistentPathFailClosed()
    {
        string regularFile = Path.Combine(_paths.SandboxRoot, "regular-file-" + ShortId());
        File.WriteAllText(regularFile, "not a directory\n");

        bool directValid = SmokeSaveDirPolicy.TryValidate(
            _paths.FreshDisposableDir,
            regularFile,
            OsPathIdentityResolver.Instance,
            out _,
            out string directError
        );
        bool descendantValid = SmokeSaveDirPolicy.TryValidate(
            _paths.FreshDisposableDir,
            Path.Combine(regularFile, "child"),
            OsPathIdentityResolver.Instance,
            out _,
            out string descendantError
        );

        Assert.False(directValid);
        Assert.NotEmpty(directError);
        Assert.False(descendantValid);
        Assert.NotEmpty(descendantError);
    }

    [Fact]
    public void OsResolverRejectsPopulatedTempDirectoryContainingExistingSaveFile()
    {
        File.WriteAllText(Path.Combine(_paths.FreshDisposableDir, "hshop_main.json"), "{}");

        bool valid = SmokeSaveDirPolicy.TryValidate(
            _paths.FreshDisposableDir,
            _paths.FakePlayerDir,
            OsPathIdentityResolver.Instance,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void OsResolverRejectsDirectoryWithoutDisposableMarkerFile()
    {
        File.Delete(
            Path.Combine(_paths.FreshDisposableDir, SmokeSaveDirPolicy.DisposableMarkerFileName)
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            _paths.FreshDisposableDir,
            _paths.FakePlayerDir,
            OsPathIdentityResolver.Instance,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void OsResolverRejectsNonexistentDirectoryFailClosed()
    {
        string missing = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "missing." + ShortId()
        );

        bool valid = SmokeSaveDirPolicy.TryValidate(
            missing,
            _paths.FakePlayerDir,
            OsPathIdentityResolver.Instance,
            out string normalized,
            out string error
        );

        Assert.False(valid);
        Assert.Equal(string.Empty, normalized);
        Assert.NotEmpty(error);
    }

    private static class NativePosixTestMethods
    {
        [DllImport(
            "libc",
            EntryPoint = "mkfifo",
            CharSet = CharSet.Ansi,
            SetLastError = true,
            ExactSpelling = true,
            BestFitMapping = false,
            ThrowOnUnmappableChar = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Mkfifo(string pathname, uint mode);
    }
}
