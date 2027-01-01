using System;
using System.Collections.Generic;
using System.Text.Json;
using BepInEx.Logging;
using DojinshiShop.ModsBase.Runtime.Verification;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Verification;

public sealed class ProtocolRecordTests
{
    private const string LogPrefix = "[Info   :  ModProbe] ";

    [Fact]
    public void WireRecordsEmitAllRequiredFieldsIncludingEmptyValues()
    {
        using var log = new ProbeLogListener();

        ProbeLog.Start(
            new ProtocolRecords.Start
            {
                runId = "run",
                mode = "boot",
                profileId = "modsbase-boot",
                profileSha256 = "profile-digest",
                sandboxAccepted = true,
            }
        );
        ProbeLog.Result(
            new ProtocolRecords.Result
            {
                runId = "run",
                modGuid = "example.mod",
                checkId = "BootCheck",
                status = "PASS",
            }
        );
        ProbeLog.Summary(
            new ProtocolRecords.Summary
            {
                runId = "run",
                modGuid = "example.mod",
                passed = 12,
                failed = 3,
                skipped = 4,
                expected = 19,
            }
        );
        ProbeLog.Complete(
            new ProtocolRecords.Complete
            {
                runId = "run",
                mode = "boot",
                profileId = "modsbase-boot",
                profileSha256 = "profile-digest",
                status = "OK",
            }
        );

        Assert.Collection(
            log.Lines,
            line =>
                RequireRecord(
                    line,
                    "[ModSmoke] START",
                    """{"schema":2,"runId":"run","mode":"boot","profileId":"modsbase-boot","profileSha256":"profile-digest","sandboxAccepted":true}"""
                ),
            line =>
                RequireRecord(
                    line,
                    "[ModVerify] RESULT",
                    """{"schema":2,"runId":"run","modGuid":"example.mod","checkId":"BootCheck","status":"PASS","reasonCode":"","detail":""}"""
                ),
            line =>
                RequireRecord(
                    line,
                    "[ModVerify] SUMMARY",
                    """{"schema":2,"runId":"run","modGuid":"example.mod","passed":12,"failed":3,"skipped":4,"expected":19}"""
                ),
            line =>
                RequireRecord(
                    line,
                    "[ModSmoke] COMPLETE",
                    """{"schema":2,"runId":"run","mode":"boot","profileId":"modsbase-boot","profileSha256":"profile-digest","status":"OK","reasonCode":"","detail":"","failedModules":0,"exceptions":0,"suites":[]}"""
                )
        );
    }

    [Fact]
    public void CompleteEmitsPopulatedSuitesWithEscapedStrings()
    {
        using var log = new ProbeLogListener();

        ProbeLog.Complete(
            new ProtocolRecords.Complete
            {
                runId = "run",
                mode = "verify",
                profileId = "example-verify",
                profileSha256 = "profile-digest",
                status = "OK",
                suites =
                [
                    new ProtocolRecords.Suite
                    {
                        modGuid = "example.first",
                        moduleIds = ["棚\\Module", "棚\\Second"],
                        methodSignatures = ["Method(\"棚\")"],
                        patchedMethods = 1,
                        registrationSha256 = "first-digest",
                    },
                    new ProtocolRecords.Suite
                    {
                        modGuid = "example.second",
                        registrationSha256 = "second-digest",
                    },
                ],
            }
        );

        RequireRecord(
            Assert.Single(log.Lines),
            "[ModSmoke] COMPLETE",
            """{"schema":2,"runId":"run","mode":"verify","profileId":"example-verify","profileSha256":"profile-digest","status":"OK","reasonCode":"","detail":"","failedModules":0,"exceptions":0,"suites":["""
                + """{"modGuid":"example.first","moduleIds":["棚\\Module","棚\\Second"],"methodSignatures":["Method(\"棚\")"],"patchedMethods":1,"registrationSha256":"first-digest"},"""
                + """{"modGuid":"example.second","moduleIds":[],"methodSignatures":[],"patchedMethods":0,"registrationSha256":"second-digest"}]}"""
        );
    }

    [Fact]
    public void ControlCharactersUseJsonEscapesAndKeepTheRecordOnOneLine()
    {
        const string prefix = LogPrefix + "[ModVerify] RESULT ";
        const string detail = "\"\\\b\f\n\r\t\0\u000B\u001F😀";
        using var log = new ProbeLogListener();

        ProbeLog.Result(new ProtocolRecords.Result { detail = detail });

        var line = Assert.Single(log.Lines);
        Assert.Equal(
            prefix
                + """{"schema":2,"runId":"","modGuid":"","checkId":"","status":"","reasonCode":"","detail":"\"\\\b\f\n\r\t\u0000\u000B\u001F\uD83D\uDE00"}""",
            line
        );
        using var document = JsonDocument.Parse(line.AsMemory(prefix.Length));
        Assert.Equal(detail, document.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public void ShippingLogFormatterUsesThePinnedPrefixPadding()
    {
        using var source = new ManualLogSource("ModProbe");
        var message = new LogEventArgs("[ModSmoke] START {}", LogLevel.Info, source);

        Assert.Equal("[Info   :  ModProbe] [ModSmoke] START {}", message.ToString());
    }

    private static void RequireRecord(string line, string kind, string expectedJson)
    {
        var prefix = LogPrefix + kind + " ";
        Assert.Equal(prefix + expectedJson, line);
        using var document = JsonDocument.Parse(line.AsMemory(prefix.Length));
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
    }

    private sealed class ProbeLogListener : ILogListener
    {
        internal ProbeLogListener() => Logger.Listeners.Add(this);

        internal List<string> Lines { get; } = [];

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (string.Equals(eventArgs.Source.SourceName, "ModProbe", StringComparison.Ordinal))
                Lines.Add(eventArgs.ToString());
        }

        public void Dispose() => Logger.Listeners.Remove(this);
    }
}
