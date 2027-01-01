using System;
using DojinshiShop.ModsBase.Runtime.Verification;
using DojinshiShop.ZeroDay;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class ProbeProfileTests
{
    [Fact]
    public void LoadReadsTheEmbeddedModsBaseBootProfile()
    {
        var args = new ProbeArguments(
            "boot",
            "unused",
            "test",
            "modsbase-boot",
            "857c3db3065d1ba7f9d9f87dd0056d9eeb7321b04d76caa88a562f76a4ef6fb2"
        );

        var profile = ProbeProfile.Load(args, typeof(ProbeProfile).Assembly, "modsbase-boot.json");

        Assert.Equal(2, profile.schema);
        Assert.Equal("modsbase-boot", profile.profileId);
        Assert.Equal("boot", profile.mode);
        Assert.Empty(profile.suites);
    }

    [Fact]
    public void LoadReadsTheEmbeddedZeroDayReleaseSuiteAndItsPins()
    {
        var args = new ProbeArguments(
            "verify",
            "unused",
            "test",
            "zero-day-release",
            "c048bec00feb2047ba379999329254661af1d1752c3e9cebfdda5de6db48c407"
        );

        var profile = ProbeProfile.Load(
            args,
            typeof(ZeroDayPlugin).Assembly,
            "zero-day-release.json"
        );

        Assert.Equal(2, profile.schema);
        Assert.Equal("zero-day-release", profile.profileId);
        Assert.Equal("verify", profile.mode);
        var suite = Assert.Single(profile.suites);
        Assert.Equal("com.dojinshishop.zeroday", suite.modGuid);
        Assert.Equal(7, suite.moduleIds.Length);
        Assert.Equal(12, suite.checkIds.Length);
        Assert.Equal(95, suite.methodSignatures.Length);
        Assert.Equal(95, suite.patchedMethods);
        Assert.Equal(101, suite.ownerMethodPairs);
        Assert.Equal(136, suite.registrations);
        Assert.Equal(
            "b7ab2f05f50d61fda60e7c26e95a11b1ba26d469feef654f296ffe4b6253bd88",
            suite.registrationSha256
        );
    }

    [Theory]
    [InlineData("""{"schema":2,"profileId":"test","mode":"boot"}""")]
    [InlineData("""{"schema":"2","profileId":"test","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":02,"profileId":"test","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":2e0,"profileId":"test","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":2147483648,"profileId":"test","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":2,"schem\u0061":2,"profileId":"test","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":2,"profileId":"\uD800","mode":"boot","suites":[]}""")]
    [InlineData("""{"schema":2,"profileId":"test","mode":"boot","suites":{}}""")]
    [InlineData("""{"schema":2,"profileId":"test","mode":"boot","suites":[],"extra":0}""")]
    [InlineData("""{"schema":2,"profileId":"test","mode":"boot","suites":[],}""")]
    [InlineData("""{"schema":2,"profileId":"test","mode":"boot","suites":[]} true""")]
    public void ParseRejectsInvalidProfiles(string json) =>
        Assert.Throws<FormatException>(() => ProbeProfileJson.Parse(json));

    [Theory]
    [InlineData("")]
    [InlineData(""","modGuid":"duplicate","registrationSha256":"sha" """)]
    [InlineData(""","registrationSha256":null""")]
    public void ParseRejectsInvalidSuiteFields(string lastFields) =>
        Assert.Throws<FormatException>(() =>
            ProbeProfileJson.Parse(
                """{"schema":2,"profileId":"test","mode":"verify","suites":[{"modGuid":"test","moduleIds":[],"checkIds":[],"methodSignatures":[],"patchedMethods":0,"ownerMethodPairs":0,"registrations":0"""
                    + lastFields
                    + "}]}"
            )
        );

    [Theory]
    [InlineData("null")]
    [InlineData("[123]")]
    [InlineData("""["module",]""")]
    public void ParseRejectsInvalidSuiteArrays(string moduleIds) =>
        Assert.Throws<FormatException>(() =>
            ProbeProfileJson.Parse(
                """{"schema":2,"profileId":"test","mode":"verify","suites":[{"modGuid":"test","moduleIds":"""
                    + moduleIds
                    + ""","checkIds":[],"methodSignatures":[],"patchedMethods":0,"ownerMethodPairs":0,"registrations":0,"registrationSha256":"sha"}]}"""
            )
        );

    [Fact]
    public void ParseAcceptsReorderedFieldsAndDecodesStringEscapes()
    {
        var profile = ProbeProfileJson.Parse(
            """{"suites":[],"mode":"boot","profileId":"\u68da\/\"\uD83D\uDE00\\\b\f\n\r\t","schema":2}"""
        );

        Assert.Equal("棚/\"😀\\\b\f\n\r\t", profile.profileId);
        Assert.Empty(profile.suites);
    }
}
