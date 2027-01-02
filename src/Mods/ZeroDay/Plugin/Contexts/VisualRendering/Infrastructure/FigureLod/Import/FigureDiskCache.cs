using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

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
        if (immutableSource is not null)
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
