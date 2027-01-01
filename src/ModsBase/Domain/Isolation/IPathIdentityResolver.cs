using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Isolation;

public enum DisposableDirectoryState
{
    NotFound,
    NotFresh,
    FreshDisposable,
}

public enum PathProbeKind
{
    Indeterminate = 0,
    Directory,
    NotFound,
    NotDirectory,
}

public enum LinkProbeKind
{
    Indeterminate = 0,
    NotLink,
    Link,
    NotFound,
}

[StructLayout(LayoutKind.Auto)]
public readonly struct PathIdentity : IEquatable<PathIdentity>
{
    public PathIdentity(ulong volumeId, ulong fileIdHigh, ulong fileIdLow, string canonicalPath)
    {
        VolumeId = volumeId;
        FileIdHigh = fileIdHigh;
        FileIdLow = fileIdLow;
        CanonicalPath = canonicalPath ?? string.Empty;
    }

    public ulong VolumeId { get; }

    public ulong FileIdHigh { get; }

    public ulong FileIdLow { get; }

    public string CanonicalPath { get; }

    public bool HasFileId => FileIdHigh != 0 || FileIdLow != 0;

    public bool Equals(PathIdentity other) =>
        HasFileId
        && other.HasFileId
        && VolumeId == other.VolumeId
        && FileIdHigh == other.FileIdHigh
        && FileIdLow == other.FileIdLow;

    public override bool Equals(object? obj) => obj is PathIdentity other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(VolumeId, FileIdHigh, FileIdLow);

    public static bool operator ==(PathIdentity left, PathIdentity right) => left.Equals(right);

    public static bool operator !=(PathIdentity left, PathIdentity right) => !left.Equals(right);
}

public interface IPathIdentityResolver
{
    PathProbeKind ProbePath(string path);

    LinkProbeKind ProbeLink(string path);

    bool TryResolveIdentity(string path, out PathIdentity identity);

    DisposableDirectoryState InspectDisposableDirectory(string path, string markerFileName);

    IReadOnlyList<string> GetAllowedTempRoots();
}
