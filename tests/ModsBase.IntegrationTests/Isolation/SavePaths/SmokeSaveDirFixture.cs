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

namespace DojinshiShop.ModsBase.IntegrationTests.Isolation;

[CollectionDefinition("SmokeSaveDirIntegration", DisableParallelization = true)]
public sealed class SmokeSaveDirIntegrationSuite;

internal sealed class SmokeSaveDirFixture : IDisposable
{
    internal string SandboxRoot { get; }

    internal string FakePlayerDir { get; }

    internal string FakePlayerChild { get; }

    internal string FreshDisposableDir { get; }

    internal SmokeSaveDirFixture()
    {
        string suffix = Guid.NewGuid().ToString("N")[..8];
        SandboxRoot = Path.Combine(Path.GetTempPath(), "dojinshi-save-iso-test." + suffix);
        FakePlayerDir = Path.Combine(SandboxRoot, "fakePlayer");
        FakePlayerChild = Path.Combine(FakePlayerDir, "child");
        FreshDisposableDir = Path.Combine(
            Path.GetTempPath(),
            SmokeSaveDirPolicy.DisposableDirPrefix + "itest." + suffix
        );

        Directory.CreateDirectory(FakePlayerChild);
        Directory.CreateDirectory(FreshDisposableDir);
        WriteMarker(FreshDisposableDir);
    }

    public void Dispose()
    {
        TryDeleteDirectory(SandboxRoot);
        TryDeleteDirectory(FreshDisposableDir);
    }

    internal static string ShortId() => Guid.NewGuid().ToString("N")[..8];

    internal static void WriteMarker(string directory) =>
        File.WriteAllText(
            Path.Combine(directory, SmokeSaveDirPolicy.DisposableMarkerFileName),
            "dojinshi-smoke-disposable-v1\n"
        );

    internal static void TryDeleteLinkOrDir(string path)
    {
        FileInfo fileInfo = new(path);
        if (fileInfo.Exists || fileInfo.LinkTarget != null)
        {
            File.Delete(path);
        }
        else if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: false);
        }
    }

    internal static void TryDeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
