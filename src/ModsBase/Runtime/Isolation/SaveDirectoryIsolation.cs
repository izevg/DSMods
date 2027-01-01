using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using DojinshiShop.ModsBase.Domain.Isolation;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using HarmonyLib;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using Hshop.Game.Gacha;
using Hshop.UI.ViewModels;

namespace DojinshiShop.ModsBase.Runtime.Isolation;

internal sealed class SaveDirectoryIsolation : IDisposable
{
    private readonly IPathIdentityResolver _paths;
    private readonly string _root;
    private readonly string _marker;
    private readonly string _tempRoot;
    private readonly PathIdentity _tempRootId;
    private readonly PathIdentity _rootId;
    private readonly PathIdentity _markerId;
    private readonly TeardownScope _scope = new();
    private static SaveDirectoryIsolation? s_guard;

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The teardown scope owns the acquired binding lease."
    )]
    private SaveDirectoryIsolation(
        string root,
        (string Path, PathIdentity Identity) tempRoot,
        IPathIdentityResolver paths
    )
    {
        _paths = paths;
        _root = root;
        _marker = Path.Combine(root, SmokeSaveDirPolicy.DisposableMarkerFileName);
        (_tempRoot, _tempRootId) = tempRoot;
        _rootId = Identity(root);
        _markerId = MarkerIdentity();
        var bindings = SaveDirectoryLease.Acquire(
            root,
            new(static () => SaveSystem.Dir, static path => SaveSystem.Dir = path),
            new(static () => HsProfile.Dir, static path => HsProfile.Dir = path),
            () =>
            {
                Validate();
                HsProfile.Unload();
            }
        );
        _scope.Register(bindings.Dispose);
    }

    internal static SaveDirectoryIsolation Acquire(
        string requested,
        string persistent,
        IPathIdentityResolver? resolver = null
    )
    {
        resolver ??= OsPathIdentityResolver.Instance;
        if (
            !SmokeSaveDirPolicy.TryValidate(
                requested,
                persistent,
                resolver,
                out string root,
                out var tempRoot,
                out string error
            )
        )
            throw new IOException(error);
        if (HsProfile.dirty)
            throw new IOException("Cached profile has pending writes.");
        return new SaveDirectoryIsolation(root, tempRoot, resolver);
    }

    internal void Validate()
    {
        if (
            !string.Equals(SaveSystem.Dir, _root, StringComparison.Ordinal)
            || !string.Equals(HsProfile.Dir, _root, StringComparison.Ordinal)
        )
            throw new IOException("Save isolation globals changed.");
        VerifyPhysicalRoot();
        var allowed = ShippingPaths()
            .SelectMany(path => new[] { path, SaveFiles.Bak(path), path + ".tmp" })
            .Append(HsProfile.PathNow + ".bad")
            .Append(_marker)
            .ToHashSet(StringComparer.Ordinal);
        if (allowed.Any(path => !Inside(path)))
            throw new IOException("A shipping save path escapes isolation.");

        foreach (string entry in Directory.EnumerateFileSystemEntries(_root))
        {
            if (
                !allowed.Contains(entry)
                || !OsPathIdentityResolver.IsLocalSingleLinkFile(_root, entry)
            )
                throw new IOException("Unexpected, linked or non-regular save file.");
        }
    }

    private static string[] ShippingPaths()
    {
        string slot = SaveSystem.MainSlot;
        return
        [
            SaveSystem.PathFor(slot),
            DepthSaves.PathFor(slot),
            CleanSystem.PathFor(slot),
            GachaSystem.PathFor(slot),
            HsProfile.PathNow,
        ];
    }

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The teardown scope owns the installed write-guard lease."
    )]
    internal void ProtectShippingWrites()
    {
        if (s_guard is not null)
            throw new InvalidOperationException("A save isolation guard is already active.");
        var plan = new PatchPlan();
        plan.Prefix(
            AccessTools.DeclaredMethod(typeof(SaveFiles), nameof(SaveFiles.WriteAtomic)),
            BeforeAtomicWrite
        );
        plan.Prefix(
            AccessTools.DeclaredMethod(typeof(HsProfile), nameof(HsProfile.Save)),
            BeforeProfileSave
        );
        plan.Prefix(
            AccessTools.DeclaredPropertyGetter(typeof(HsProfile), nameof(HsProfile.Data)),
            BeforeProfileAccess
        );
        plan.Prefix(
            AccessTools.DeclaredMethod(typeof(SaveSystem), nameof(SaveSystem.Read)),
            ValidateGuard
        );
        var lease = PatchInstaller.Install(
            "com.dojinshishop.modsbase.probeisolation",
            plan,
            static _ => { }
        );
        s_guard = this;
        _scope.Register(() =>
        {
            s_guard = null;
            lease.Dispose();
        });
    }

    private static void ValidateGuard() => s_guard?.Validate();

    private static void BeforeProfileSave(bool force)
    {
        if (HsProfile.data is not null && (HsProfile.dirty || force))
            ValidateGuard();
    }

    private static void BeforeProfileAccess()
    {
        if (
            HsProfile.data is null
            || !string.Equals(HsProfile.loadedFrom, HsProfile.PathNow, StringComparison.Ordinal)
        )
            ValidateGuard();
    }

    private static void BeforeAtomicWrite(string path)
    {
        if (s_guard is not { } lease)
            return;
        lease.Validate();
        if (!ShippingPaths().Contains(path, StringComparer.Ordinal))
            throw new IOException("Refusing an unsafe shipping write.");
    }

    private void VerifyPhysicalRoot()
    {
        if (
            !_paths.TryResolveIdentity(_tempRoot, out PathIdentity tempRootId)
            || tempRootId != _tempRootId
            || !string.Equals(
                tempRootId.CanonicalPath,
                _tempRootId.CanonicalPath,
                StringComparison.Ordinal
            )
        )
            throw new IOException("Save isolation temporary root changed.");

        VerifyBelowTempRoot();
        PathIdentity actual = Identity(_root);
        if (
            actual != _rootId
            || !string.Equals(actual.CanonicalPath, _rootId.CanonicalPath, StringComparison.Ordinal)
            || MarkerIdentity() != _markerId
            || !OsPathIdentityResolver.IsLocalSingleLinkFile(_root, _marker)
        )
            throw new IOException("Save isolation root or marker changed.");
    }

    private void VerifyBelowTempRoot()
    {
        StringComparison comparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        string? fileSystemRoot = Path.GetPathRoot(_root);
        for (
            string? parent = Path.GetDirectoryName(_root);
            !string.Equals(parent, _tempRoot, comparison);
            parent = Path.GetDirectoryName(parent)
        )
        {
            if (
                parent is null
                || string.Equals(parent, fileSystemRoot, comparison)
                || _paths.ProbeLink(parent) != LinkProbeKind.NotLink
            )
                throw new IOException("Save isolation ancestor is linked or unavailable.");
        }
    }

    private bool Inside(string path) =>
        Path.IsPathFullyQualified(path)
        && string.Equals(
            Path.GetDirectoryName(Path.GetFullPath(path)),
            _root,
            StringComparison.Ordinal
        );

    private PathIdentity Identity(string path)
    {
        if (
            _paths.ProbeLink(path) == LinkProbeKind.NotLink
            && _paths.TryResolveIdentity(path, out PathIdentity identity)
        )
            return identity;
        throw new IOException("Physical save identity is unavailable.");
    }

    private PathIdentity MarkerIdentity() =>
        OsPathIdentityResolver.TryResolveFileIdentity(_marker, out PathIdentity identity)
            ? identity
            : throw new IOException("Physical save marker is unavailable.");

    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "A lease rollback must expose restoration failures."
    )]
    public void Dispose() => _scope.Dispose();
}
