using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DojinshiShop.ModsBase.IntegrationTests.Architecture;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class LauncherProcessTests
{
    [Fact]
    public async Task LauncherRequiresTheFakeGameProcessToExitSuccessfully()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("python3")
            {
                WorkingDirectory = Path.Combine(
                    AssemblyDependencyTests.RepositoryRoot,
                    "scripts",
                    "smoke"
                ),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                ArgumentList = { "-B", "-E", "-m", "fixtures.process_cases" },
            },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));

        Assert.True(process.Start());
        try
        {
            string output = await process.StandardOutput.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);

            Assert.Equal(0, process.ExitCode);
            Assert.Equal(
                [
                    "fake-zero-exit",
                    "fake-delayed-arm-and-clean-exit",
                    "fake-launcher-relative-unicode-paths",
                    "fake-proton-wrapper-isolation",
                    "fake-desktop-socket-discovery",
                    "fake-nonzero-exit",
                    "fake-timeout-after-ok",
                    "fake-forced-kill",
                    "fake-launcher-only",
                ],
                output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            );
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }
}
