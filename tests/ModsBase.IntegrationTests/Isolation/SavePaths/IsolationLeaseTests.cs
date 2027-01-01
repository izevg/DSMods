using System;
using System.Collections.Generic;
using System.IO;
using DojinshiShop.ModsBase.Domain.Isolation;
using DojinshiShop.ModsBase.Runtime.Isolation;
using Hshop.Game;
using Hshop.UI.ViewModels;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Isolation;

[Collection("SmokeSaveDirIntegration")]
public sealed class IsolationLeaseTests
{
    [Fact]
    public void LinkProbesStopBelowTheMatchedTempRoot()
    {
        using var paths = new SmokeSaveDirFixture();
        var (tempRoot, parent, root) = CreateNestedSaveDirectory(paths);
        var probes = new List<string>();
        var resolver = new ScopedTempRootResolver(
            tempRoot,
            path =>
            {
                probes.Add(path);
                if (
                    string.Equals(path, tempRoot, StringComparison.Ordinal)
                    || string.Equals(path, paths.SandboxRoot, StringComparison.Ordinal)
                )
                    return LinkProbeKind.Link;
                if (string.Equals(path, Path.GetPathRoot(path), StringComparison.Ordinal))
                    return LinkProbeKind.Indeterminate;
                return OsPathIdentityResolver.Instance.ProbeLink(path);
            }
        );
        using var lease = SaveDirectoryIsolation.Acquire(root, paths.FakePlayerDir, resolver);

        probes.Clear();
        lease.Validate();

        Assert.Equal(new[] { parent, root }, probes);
    }

    [Fact]
    public void ASymlinkBelowTheMatchedTempRootInvalidatesAnActiveShippingLease()
    {
        using var paths = new SmokeSaveDirFixture();
        var (tempRoot, parent, root) = CreateNestedSaveDirectory(paths);
        var resolver = new ScopedTempRootResolver(tempRoot);
        using var lease = SaveDirectoryIsolation.Acquire(root, paths.FakePlayerDir, resolver);
        string movedParent = Path.Combine(tempRoot, "moved-parent");
        Directory.Move(parent, movedParent);
        Directory.CreateSymbolicLink(parent, movedParent);
        try
        {
            var error = Assert.Throws<IOException>(lease.Validate);

            Assert.Equal("Save isolation ancestor is linked or unavailable.", error.Message);
        }
        finally
        {
            Directory.Delete(parent);
        }
    }

    [Fact]
    public void AReplacedTempRootInvalidatesAnActiveShippingLeaseWithTheSameSaveFiles()
    {
        using var paths = new SmokeSaveDirFixture();
        var (tempRoot, parent, root) = CreateNestedSaveDirectory(paths);
        var resolver = new ScopedTempRootResolver(tempRoot);
        using var lease = SaveDirectoryIsolation.Acquire(root, paths.FakePlayerDir, resolver);
        string previousTempRoot = Path.Combine(paths.SandboxRoot, "previous-temp");
        Directory.Move(tempRoot, previousTempRoot);
        Directory.CreateDirectory(tempRoot);
        Directory.Move(Path.Combine(previousTempRoot, Path.GetFileName(parent)), parent);

        var error = Assert.Throws<IOException>(lease.Validate);

        Assert.Equal("Save isolation temporary root changed.", error.Message);
    }

    [Fact]
    public void AReplacedMarkerInvalidatesAnActiveShippingLease()
    {
        using var paths = new SmokeSaveDirFixture();
        using var lease = SaveDirectoryIsolation.Acquire(
            paths.FreshDisposableDir,
            paths.FakePlayerDir
        );
        string marker = Path.Combine(
            paths.FreshDisposableDir,
            SmokeSaveDirPolicy.DisposableMarkerFileName
        );
        File.Move(marker, Path.Combine(paths.SandboxRoot, "original-marker"));
        SmokeSaveDirFixture.WriteMarker(paths.FreshDisposableDir);

        Assert.Throws<IOException>(lease.Validate);
    }

    [Fact]
    public void DoubleRestoreDoesNotWriteTheShippingGlobalsAgain()
    {
        using var paths = new SmokeSaveDirFixture();
        string? originalSave = SaveSystem.Dir;
        string? originalProfile = HsProfile.Dir;
        using var lease = SaveDirectoryIsolation.Acquire(
            paths.FreshDisposableDir,
            paths.FakePlayerDir
        );
        lease.Dispose();
        SaveSystem.Dir = paths.FakePlayerDir;
        try
        {
            lease.Dispose();

            Assert.Equal(paths.FakePlayerDir, SaveSystem.Dir);
            Assert.Equal(originalProfile, HsProfile.Dir);
        }
        finally
        {
            SaveSystem.Dir = originalSave;
        }
    }

    [Fact]
    public void AnAssignmentThatThrowsAfterWritingRestoresBothBindings()
    {
        string? save = "prior-save";
        string? profile = "prior-profile";
        var saveBinding = new SaveDirectoryLease.Binding(() => save, value => save = value);
        var profileBinding = new SaveDirectoryLease.Binding(
            () => profile,
            value =>
            {
                profile = value;
                if (string.Equals(value, "isolated", StringComparison.Ordinal))
                    throw new IOException("setter failed after writing");
            }
        );

        Assert.Throws<IOException>(() =>
            SaveDirectoryLease.Acquire("isolated", saveBinding, profileBinding, static () => { })
        );
        Assert.Equal("prior-save", save);
        Assert.Equal("prior-profile", profile);
    }

    [Fact]
    public void ADoubleRestoreFailureReportsBothBindings()
    {
        string? save = "prior-save";
        string? profile = "prior-profile";
        var saveBinding = new SaveDirectoryLease.Binding(
            () => save,
            value => save = RejectRestore(value)
        );
        var profileBinding = new SaveDirectoryLease.Binding(
            () => profile,
            value => profile = RejectRestore(value)
        );
        using var lease = SaveDirectoryLease.Acquire(
            "isolated",
            saveBinding,
            profileBinding,
            static () => { }
        );

        var error = Assert.Throws<AggregateException>(lease.Dispose);

        Assert.Equal(2, error.InnerExceptions.Count);
    }

    private static string RejectRestore(string? value) =>
        string.Equals(value, "isolated", StringComparison.Ordinal)
            ? "isolated"
            : throw new IOException(value);

    private static (string TempRoot, string Parent, string Root) CreateNestedSaveDirectory(
        SmokeSaveDirFixture paths
    )
    {
        string tempRoot = Path.Combine(paths.SandboxRoot, "temp");
        string parent = Path.Combine(tempRoot, "parent");
        string root = Path.Combine(parent, SmokeSaveDirPolicy.DisposableDirPrefix + "nested");
        Directory.CreateDirectory(root);
        SmokeSaveDirFixture.WriteMarker(root);
        return (tempRoot, parent, root);
    }

    private sealed class ScopedTempRootResolver(
        string tempRoot,
        Func<string, LinkProbeKind>? probeLink = null
    ) : IPathIdentityResolver
    {
        public PathProbeKind ProbePath(string path) =>
            OsPathIdentityResolver.Instance.ProbePath(path);

        public LinkProbeKind ProbeLink(string path) =>
            probeLink?.Invoke(path) ?? OsPathIdentityResolver.Instance.ProbeLink(path);

        public bool TryResolveIdentity(string path, out PathIdentity identity) =>
            OsPathIdentityResolver.Instance.TryResolveIdentity(path, out identity);

        public DisposableDirectoryState InspectDisposableDirectory(
            string path,
            string markerFileName
        ) => OsPathIdentityResolver.Instance.InspectDisposableDirectory(path, markerFileName);

        public IReadOnlyList<string> GetAllowedTempRoots() => [tempRoot];
    }
}
