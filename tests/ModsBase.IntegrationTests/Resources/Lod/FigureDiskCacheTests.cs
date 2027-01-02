using System.IO;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources.Lod;

public sealed class FigureDiskCacheTests
{
    [Fact]
    public void WriteReadIndexRoundTripsAndRejectsCorruptedPayloads()
    {
        using var folder = new TemporaryDirectory();
        var cache = new FigureDiskCache(folder.Path);
        var geometry = new FigureGeometry(
            [
                new(
                    new Vector3(0, 0, 0),
                    Vector3.UnitZ,
                    new Vector4(1, 0, 0, 1),
                    new Vector2(0, 0)
                ),
                new(
                    new Vector3(1, 0, 0),
                    Vector3.UnitZ,
                    new Vector4(1, 0, 0, 1),
                    new Vector2(1, 0)
                ),
                new(
                    new Vector3(0, 1, 0),
                    Vector3.UnitZ,
                    new Vector4(1, 0, 0, 1),
                    new Vector2(0, 1)
                ),
            ],
            [0, 1, 2],
            [new(0, 3, 0, 0, 3)]
        );
        byte[] sourceKey = [10, 20, 30, 40];
        byte[] key = FigureCacheFormat.GeometryKey([sourceKey], FigureLodKind.VisualLod1);

        cache.Write(geometry, FigureLodKind.VisualLod1, key, sourceKey);

        FigureGeometry? fromIndex = cache.FromIndex(sourceKey, FigureLodKind.VisualLod1);
        Assert.NotNull(fromIndex);
        Assert.Equal(3, fromIndex!.Vertices.Length);

        string flodPath = Directory.GetFiles(folder.Path, "*.flod")[0];
        byte[] bytes = File.ReadAllBytes(flodPath);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(flodPath, bytes);

        Assert.Null(cache.Read(key, FigureLodKind.VisualLod1));
    }

    [Fact]
    public void InflightMarkerRejectsDuplicateOwnerAndOnlyClearsForMatchingOwner()
    {
        using var folder = new TemporaryDirectory();
        var cache = new FigureDiskCache(folder.Path);

        cache.Mark("owner-a", "probe details");
        Assert.True(File.Exists(cache.Marker));
        Assert.Throws<IOException>(() => cache.Mark("owner-b", "conflict"));
        Assert.False(cache.ClearMarker("owner-b"));
        Assert.True(File.Exists(cache.Marker));
        Assert.True(cache.ClearMarker("owner-a"));
        Assert.False(File.Exists(cache.Marker));
        Assert.True(cache.ClearMarker("owner-a"));
    }
}
