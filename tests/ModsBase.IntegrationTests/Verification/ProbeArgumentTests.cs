using System;
using System.Linq;
using DojinshiShop.ModsBase.Runtime.Verification;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class ProbeArgumentTests
{
    private const string Pin =
        "example:" + "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("-hsModSmoke", "", "boot")]
    [InlineData("-hsModVerify", "", "verify")]
    [InlineData("-hsModSmoke", "-hsModVerify", "verify")]
    public void ExplicitOptionsSelectTheExpectedMode(string first, string second, string mode)
    {
        string[] args =
        [
            "game.exe",
            "-hsNoSteam",
            "-hsMute",
            first,
            second,
            "-hsModSaveDir",
            "/tmp/a lab",
            "-hsModRunId",
            "test-7",
            "-hsModProfile",
            Pin,
        ];

        ProbeArguments actual = ProbeArguments.Parse(args.Where(arg => arg.Length != 0).ToArray());

        Assert.Equal(new ProbeArguments(mode, "/tmp/a lab", "test-7", "example", Pin[8..]), actual);
    }

    [Theory]
    [InlineData("-hsModSmoke", "-hsModSmoke", Pin)]
    [InlineData("-hsModSmoke", "-hsNoSteam", Pin)]
    [InlineData("-hsModVerify", "-hsModRunId", Pin)]
    [InlineData("-hsModSmoke", "-hsModUnknown", Pin)]
    [InlineData("-hsModSmoke", "-foo", Pin)]
    [InlineData("-hsModSmoke", "-screen-fullscreen", Pin)]
    [InlineData("-hsModSmoke", "", "example")]
    [InlineData("", "", Pin)]
    public void InvalidProbeOptionsFailBeforeHostPublication(
        string first,
        string second,
        string profile
    )
    {
        string[] args =
        [
            "game.exe",
            "-hsNoSteam",
            "-hsMute",
            first,
            second,
            "-hsModSaveDir",
            "/tmp/a lab",
            "-hsModRunId",
            "test-7",
            "-hsModProfile",
            profile,
        ];

        Assert.Throws<ArgumentException>(() =>
            ProbeArguments.Parse(args.Where(arg => arg.Length != 0).ToArray())
        );
    }

    [Fact]
    public void NormalGameArgumentsLeaveTheProbeDormant() =>
        Assert.False(ProbeArguments.IsRequested(["game.exe", "-screen-fullscreen", "0"]));
}
