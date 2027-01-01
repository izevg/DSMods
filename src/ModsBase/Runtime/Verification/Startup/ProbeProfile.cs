using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DojinshiShop.ModsBase.Runtime.Verification;

[SuppressMessage("Design", "CA1051", Justification = "Internal probe profile data.")]
internal sealed class ProbeProfile
{
    public int schema;
    public string profileId = "";
    public string mode = "";
    public Suite[] suites = [];

    internal static ProbeProfile Load(ProbeArguments args, Assembly owner, string resource)
    {
        using Stream stream =
            owner.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded probe profile.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        if (!string.Equals(Digest(bytes), args.ProfileSha256, StringComparison.Ordinal))
            throw new InvalidOperationException("Probe profile digest mismatch.");

        var profile = ProbeProfileJson.Parse(new UTF8Encoding(false, true).GetString(bytes));
        if (
            profile.schema != 2
            || !string.Equals(profile.mode, args.Mode, StringComparison.Ordinal)
            || !string.Equals(profile.profileId, args.ProfileId, StringComparison.Ordinal)
        )
            throw new InvalidOperationException("Probe profile identity or mode mismatch.");
        return profile;
    }

    [SuppressMessage(
        "Globalization",
        "CA1308",
        Justification = "Protocol digest uses lowercase hex."
    )]
    internal static string Digest(byte[] data)
    {
        using var hash = SHA256.Create();
        return BitConverter
            .ToString(hash.ComputeHash(data))
            .Replace("-", "", StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    [SuppressMessage("Design", "CA1051", Justification = "Internal probe suite data.")]
    internal sealed class Suite
    {
        public string modGuid = "";
        public string[] moduleIds = [];
        public string[] checkIds = [];
        public string[] methodSignatures = [];
        public int patchedMethods;
        public int ownerMethodPairs;
        public int registrations;
        public string registrationSha256 = "";
    }
}
