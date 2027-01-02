using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal static class FigureProviderCheck
{
    private const string ProviderGuid = "doujinshop.customitems";
    private static readonly (Version Version, string Sha256)[] ApprovedProviders =
    [
        (new Version(1, 14, 1), "36A443F439435DF060AF20403EEDB4ADE8DA192FF28F2F7BD67424F90FF5FF49"),
        (new Version(1, 15, 0), "5B6D25BB511963C970B0EE5835F9FADC139DA7AF966AEBFB3C091E4072B3936C"),
    ];
    private static readonly NamespacedId ProviderJob = new(
        "com.dojinshishop.zeroday",
        "figure-provider-check"
    );

    private static IModContext? s_context;
    private static CancellationTokenSource? s_cancellation;
    private static int s_generation;
    private static int s_verifiedGeneration;
    private static bool s_scheduled;
    private static bool s_verified;

    internal static bool IsVerified => s_verified;

    internal static void Connect(IModContext context)
    {
        s_context = context;
        context.OnTeardown(() =>
        {
            if (ReferenceEquals(s_context, context))
            {
                s_context = null;
                Reset();
            }
        });
    }

    internal static void Request(string allowCustom)
    {
        if (s_verified || s_scheduled || string.IsNullOrWhiteSpace(allowCustom))
        {
            return;
        }

        IModContext? context = s_context;
        if (context is not null)
        {
            PortStatus status = context.Scheduler.TryRun(ProviderJob, 0.05, RunMetadataStep);
            if (status != PortStatus.Ready)
            {
                return;
            }
        }
        else
        {
            RunMetadataStep(1.0);
        }
    }

    internal static void PumpMainThread()
    {
        if (
            !s_verified
            && Volatile.Read(ref s_verifiedGeneration) == s_generation
            && s_generation > 0
        )
        {
            s_verified = true;
        }
    }

    internal static void Reset()
    {
        s_generation++;
        Volatile.Write(ref s_verifiedGeneration, 0);
        s_scheduled = false;
        s_verified = false;
        s_context?.Scheduler.Cancel(ProviderJob);
        CancellationTokenSource? previous = Interlocked.Exchange(ref s_cancellation, null);
        previous?.Cancel();
        previous?.Dispose();
    }

    internal static void SetVerifiedForTest(bool verified)
    {
        s_verified = verified;
        s_scheduled = verified;
    }

    internal static bool TryGetApprovedHash(Version? version, out string? expectedHash)
    {
        if (version is not null)
        {
            foreach ((Version approvedVersion, string approvedHash) in ApprovedProviders)
            {
                if (approvedVersion == version)
                {
                    expectedHash = approvedHash;
                    return true;
                }
            }
        }

        expectedHash = null;
        return false;
    }

    internal static bool MatchesApprovedProvider(Version? version, string? path) =>
        TryGetApprovedHash(version, out string? expectedHash)
        && !string.IsNullOrWhiteSpace(path)
        && MatchesFileHash(path, expectedHash!, CancellationToken.None);

    private static bool RunMetadataStep(double grantedMs)
    {
        if (s_scheduled)
        {
            return true;
        }

        s_scheduled = true;
        if (
            string.IsNullOrWhiteSpace(Paths.BepInExConfigPath)
            || Chainloader.PluginInfos is null
            || !Chainloader.PluginInfos.TryGetValue(ProviderGuid, out PluginInfo? info)
            || info is null
            || !TryGetApprovedHash(info.Metadata.Version, out string? expectedHash)
            || string.IsNullOrWhiteSpace(info.Location)
        )
        {
            return true;
        }

        int generation = ++s_generation;
        var cts = new CancellationTokenSource();
        CancellationTokenSource? old = Interlocked.Exchange(ref s_cancellation, cts);
        old?.Cancel();
        old?.Dispose();
        string location = info.Location;
        string expected = expectedHash!;
        CancellationToken token = cts.Token;
        ThreadPool.QueueUserWorkItem(_ => VerifyHash(location, expected, generation, token));
        return true;
    }

    private static void VerifyHash(
        string path,
        string expectedHash,
        int generation,
        CancellationToken token
    )
    {
        if (MatchesFileHash(path, expectedHash, token))
        {
            Volatile.Write(ref s_verifiedGeneration, generation);
        }
    }

    private static bool MatchesFileHash(string path, string expectedHash, CancellationToken token)
    {
        try
        {
            if (token.IsCancellationRequested || !File.Exists(path))
            {
                return false;
            }

            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(stream);
            if (token.IsCancellationRequested)
            {
                return false;
            }

            string hex = BitConverter
                .ToString(digest)
                .Replace("-", string.Empty, StringComparison.Ordinal);
            return string.Equals(hex, expectedHash, StringComparison.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Verification remains false on unreadable provider files.
            return false;
        }
    }
}
