using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal sealed record ProbeArguments(
    string Mode,
    string SaveDir,
    string RunId,
    string ProfileId,
    string ProfileSha256
)
{
    private static readonly Regex RunIdPattern = new(
        @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );
    private static readonly Regex ProfilePattern = new(
        @"\A(?<id>[a-z0-9][a-z0-9-]{0,63}):(?<sha>[a-f0-9]{64})\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    internal static bool IsRequested(IEnumerable<string> args) =>
        args.Skip(1).Any(arg => arg.StartsWith("-hsMod", StringComparison.OrdinalIgnoreCase));

    internal static ProbeArguments Parse(string[] args)
    {
        var flags = Collect(args);
        bool verify = flags.ContainsKey("-hsModVerify");
        if (!verify && !flags.ContainsKey("-hsModSmoke"))
            throw new ArgumentException("Probe mode is required.", nameof(args));
        string runId = Required(flags, "-hsModRunId");
        Match profile = ProfilePattern.Match(Required(flags, "-hsModProfile"));
        if (!RunIdPattern.IsMatch(runId) || !profile.Success)
            throw new ArgumentException("Invalid probe run ID or profile pin.", nameof(args));
        return new(
            verify ? "verify" : "boot",
            Required(flags, "-hsModSaveDir"),
            runId,
            profile.Groups["id"].Value,
            profile.Groups["sha"].Value
        );
    }

    private static Dictionary<string, string> Collect(string[] args)
    {
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            string flag = args[i];
            string value = flag switch
            {
                "-hsModSmoke" or "-hsModVerify" or "-hsNoSteam" or "-hsMute" => "",
                "-hsModSaveDir" or "-hsModRunId" or "-hsModProfile" => ReadValue(args, ++i),
                _ => throw new ArgumentException("Unknown probe option.", nameof(args)),
            };
            if (!flags.TryAdd(flag, value))
                throw new ArgumentException("Duplicate probe option.", nameof(args));
        }
        return flags;
    }

    private static string ReadValue(string[] args, int index) =>
        index < args.Length
        && !string.IsNullOrWhiteSpace(args[index])
        && !args[index].StartsWith('-')
        && !args[index].Any(char.IsControl)
            ? args[index]
            : throw new ArgumentException("Missing or invalid probe option value.", nameof(args));

    private static string Required(Dictionary<string, string> flags, string key) =>
        flags.TryGetValue(key, out string value)
            ? value
            : throw new ArgumentException($"Missing {key}.", nameof(flags));
}
