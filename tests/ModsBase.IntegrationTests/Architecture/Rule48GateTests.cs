using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Architecture;

public sealed class Rule48GateTests
{
    [Fact]
    public async Task ExactCapsAndExcludedDirectoriesPass()
    {
        using var tree = new TemporaryDirectory();
        string governed = tree.Create("governed");
        AddDirectories(governed, 8);
        AddFiles(governed, 4);
        AddFiles(tree.Create("governed/bin"), 5);
        AddFiles(tree.Create("governed/obj"), 5);
        AddFiles(tree.Create("governed/__pycache__"), 5);

        var actual = await Run(tree.Path);

        Assert.Equal(0, actual.ExitCode);
        Assert.Contains(
            "9 directories checked, 0 violations",
            actual.Output,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(5, 8, "5 files (max 4), 8 directories (max 8)")]
    [InlineData(4, 9, "4 files (max 4), 9 directories (max 8)")]
    public async Task FirstEntryOverEitherCapFails(int files, int directories, string diagnostic)
    {
        using var tree = new TemporaryDirectory();
        string governed = tree.Create("governed");
        AddDirectories(governed, directories);
        AddFiles(governed, files);

        var actual = await Run(tree.Path);

        Assert.Equal(1, actual.ExitCode);
        Assert.Contains($"governed: {diagnostic}", actual.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SymlinkWithExcludedNameCountsAsAFileAndItsTargetIsNeverVisited()
    {
        using var tree = new TemporaryDirectory();
        using var outside = new TemporaryDirectory();
        string governed = tree.Create("governed");
        AddFiles(outside.Path, 5);
        AddFiles(governed, 4);
        Directory.CreateSymbolicLink(Path.Combine(governed, "bin"), outside.Path);

        var actual = await Run(tree.Path);

        Assert.Equal(1, actual.ExitCode);
        Assert.Contains(
            "governed: 5 files (max 4), 0 directories",
            actual.Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "1 directories checked, 1 violations",
            actual.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task MissingRootReportsIoError()
    {
        using var tree = new TemporaryDirectory();
        string missing = Path.Combine(tree.Path, "missing");

        var actual = await Run(missing);

        Assert.Equal(2, actual.ExitCode);
        Assert.Contains("Rule 4/8 scan failed", actual.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActualRepositoryPasses()
    {
        string root = AssemblyDependencyTests.RepositoryRoot;

        var actual = await Run(root);

        Assert.Equal(0, actual.ExitCode);
        Assert.Contains("0 violations", actual.Output, StringComparison.Ordinal);
    }

    private static void AddFiles(string directory, int count)
    {
        for (int i = 0; i < count; i++)
        {
            File.WriteAllText(Path.Combine(directory, $".fixture-{i}"), "");
        }
    }

    private static void AddDirectories(string directory, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Directory.CreateDirectory(Path.Combine(directory, $"directory-{i}"));
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> Run(string root)
    {
        var info = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList =
            {
                "-B",
                Path.Combine(
                    AssemblyDependencyTests.RepositoryRoot,
                    "scripts",
                    "quality",
                    "check-rule-4-8.py"
                ),
                "--root",
                root,
            },
        };
        using Process process =
            Process.Start(info)
            ?? throw new InvalidOperationException("Could not run the physical gate.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(true);
        return (
            process.ExitCode,
            await output.ConfigureAwait(true),
            await error.ConfigureAwait(true)
        );
    }
}
