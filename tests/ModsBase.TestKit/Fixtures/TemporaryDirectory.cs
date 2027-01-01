using System;
using System.IO;

namespace DojinshiShop.ModsBase.TestKit.Fixtures;

internal sealed class TemporaryDirectory : IDisposable
{
    internal string Path { get; } = Directory.CreateTempSubdirectory("dojinshi-test-").FullName;

    internal string Create(string name) =>
        Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
