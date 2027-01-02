using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

internal sealed class ReadbackLease(SharedDirectoryMarker shared, Action onDrained)
{
    private int _released;
    private int _preserveMarker;

    internal void PreserveMarker()
    {
        Interlocked.Exchange(ref _preserveMarker, 1);
        shared.MarkQuarantined();
    }

    internal void Release()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            Complete();
        }
    }

    internal void ReleaseAsync()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            ThreadPool.QueueUserWorkItem(_ => Complete());
        }
    }

    private void Complete()
    {
        try
        {
            shared.End(Volatile.Read(ref _preserveMarker) != 0);
        }
        finally
        {
            onDrained();
        }
    }
}

internal sealed class SharedDirectoryMarker
{
    private static readonly StringComparer PathComparer =
        Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private static readonly object s_gate = new();
    private static readonly Dictionary<string, SharedDirectoryMarker> s_byDirectory = new(
        PathComparer
    );

    private readonly object _gate = new();
    private readonly string _owner = Guid.NewGuid().ToString("N");
    private int _activeCount;
    private bool _quarantined;

    private SharedDirectoryMarker(string canonicalDirectory)
    {
        Cache = new FigureDiskCache(canonicalDirectory);
    }

    internal FigureDiskCache Cache { get; }

    internal static SharedDirectoryMarker GetOrCreate(string directory)
    {
        string canonical = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        lock (s_gate)
        {
            if (!s_byDirectory.TryGetValue(canonical, out SharedDirectoryMarker? existing))
            {
                existing = new SharedDirectoryMarker(canonical);
                s_byDirectory.Add(canonical, existing);
            }

            return existing;
        }
    }

    internal void MarkQuarantined()
    {
        lock (_gate)
        {
            _quarantined = true;
        }
    }

    internal bool HasPreviousProcessCrash()
    {
        lock (_gate)
        {
            if (_quarantined)
            {
                return true;
            }

            if (_activeCount > 0)
            {
                return false;
            }

            return File.Exists(Cache.Marker);
        }
    }

    internal ReadbackLease? TryBegin(string description, Action onDrained)
    {
        lock (_gate)
        {
            if (_quarantined)
            {
                return null;
            }

            if (_activeCount == 0)
            {
                try
                {
                    Cache.Mark(_owner, description);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }

            _activeCount++;
            return new ReadbackLease(this, onDrained);
        }
    }

    internal bool End(bool preserveMarker)
    {
        lock (_gate)
        {
            if (preserveMarker)
            {
                _quarantined = true;
            }

            if (_activeCount > 0)
            {
                _activeCount--;
            }

            if (preserveMarker || _quarantined)
            {
                return true;
            }

            return _activeCount != 0 || Cache.ClearMarker(_owner);
        }
    }
}

internal sealed class ReadbackMarkerTracker
{
    private readonly SharedDirectoryMarker _shared;

    internal ReadbackMarkerTracker(string directory)
    {
        _shared = SharedDirectoryMarker.GetOrCreate(directory);
        PreviousCrashDetected = _shared.HasPreviousProcessCrash();
    }

    internal FigureDiskCache Cache => _shared.Cache;

    internal bool PreviousCrashDetected { get; }

    internal ReadbackLease? TryBegin(string description, Action onDrained) =>
        PreviousCrashDetected ? null : _shared.TryBegin(description, onDrained);
}

internal sealed class FigureDiskCache(string directory)
{
    internal const long Limit = 256L * 1024 * 1024;
    internal string Marker { get; } = Path.Combine(directory, "readback.inflight");

    internal void Mark(string owner, string details)
    {
        Directory.CreateDirectory(directory);
        using var file = new FileStream(
            Marker,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.Read
        );
        using (var writer = new StreamWriter(file, Encoding.UTF8, 1024, leaveOpen: true))
        {
            writer.WriteLine(owner);
            writer.Write(details);
        }

        file.Flush(flushToDisk: true);
    }

    internal bool ClearMarker(string owner)
    {
        try
        {
            using (
                var file = new FileStream(Marker, FileMode.Open, FileAccess.Read, FileShare.Read)
            )
            using (var text = new StreamReader(file))
            {
                if (!string.Equals(owner, text.ReadLine(), StringComparison.Ordinal))
                {
                    return false;
                }
            }

            File.Delete(Marker);
            return true;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal FigureGeometry? FromIndex(byte[] source, FigureLodKind kind)
    {
        if (source is null || source.Length == 0)
        {
            return null;
        }

        string index = Index(source, kind);
        byte[]? key = ReadBounded(index, 32);
        if (key?.Length != 32)
        {
            return null;
        }

        FigureGeometry? geometry = Read(key, kind);
        if (geometry is not null)
        {
            File.SetLastWriteTimeUtc(index, DateTime.UtcNow);
        }

        return geometry;
    }

    internal FigureGeometry? Read(byte[] key, FigureLodKind kind)
    {
        string entry = Path.Combine(directory, Hex(key) + ".flod");
        byte[]? bytes = ReadBounded(
            entry,
            FigureLodPolicy.InputLimit + FigureCacheFormat.HeaderSize
        );
        FigureGeometry? geometry = bytes is null
            ? null
            : FigureCacheFormat.Decode(bytes, kind, key);
        if (geometry is not null)
        {
            File.SetLastWriteTimeUtc(entry, DateTime.UtcNow);
        }

        return geometry;
    }

    private static byte[]? ReadBounded(string path, int limit)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete
            );
            if (stream.Length > limit)
            {
                return null;
            }

            using var reader = new BinaryReader(stream);
            byte[] bytes = reader.ReadBytes((int)stream.Length);
            return bytes.Length == stream.Length ? bytes : null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal void Write(
        FigureGeometry geometry,
        FigureLodKind kind,
        byte[] key,
        byte[]? immutableSource
    )
    {
        byte[]? encoded = FigureCacheFormat.Encode(geometry, kind, key);
        if (encoded is null)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        Publish(Path.Combine(directory, Hex(key) + ".flod"), encoded);
        if (immutableSource is { Length: > 0 })
        {
            Publish(Index(immutableSource, kind), key);
        }

        Trim();
    }

    private string Index(byte[] source, FigureLodKind kind) =>
        Path.Combine(directory, Hex(FigureCacheFormat.GeometryKey([source], kind)) + ".idx");

    private static string Hex(byte[] key) =>
        BitConverter.ToString(key).Replace("-", "", StringComparison.Ordinal);

    private static void Publish(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (
                var file = new FileStream(
                    temp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None
                )
            )
            {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                try
                {
                    File.Move(temp, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private void Trim()
    {
        var root = new DirectoryInfo(directory);
        IEnumerable<FileInfo> entries = root.EnumerateFiles("*.flod")
            .Concat(root.EnumerateFiles("*.idx"));
        FileInfo[] sorted = entries
            .OrderByDescending(static entry => entry.LastWriteTimeUtc)
            .ThenBy(static entry => entry.Name, StringComparer.Ordinal)
            .ToArray();
        long size = 0L;
        foreach (FileInfo entry in sorted)
        {
            size += entry.Length;
            if (size > Limit)
            {
                entry.Delete();
            }
        }
    }
}
