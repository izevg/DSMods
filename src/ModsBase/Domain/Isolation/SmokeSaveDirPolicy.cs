using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.Domain.Isolation;

public static class SmokeSaveDirPolicy
{
    public const string DisposableDirPrefix = "dojinshi-smoke-save.";
    public const string DisposableMarkerFileName = ".dojinshi-smoke-disposable";
    private const string ForbiddenSidecarToken = ".json";

    public static bool TryValidate(
        string? requestedDir,
        string? persistentDataPath,
        IPathIdentityResolver? resolver,
        out string normalizedDir,
        out string error
    ) =>
        TryValidate(
            requestedDir,
            persistentDataPath,
            resolver,
            out normalizedDir,
            out _,
            out error
        );

    public static bool TryValidate(
        string? requestedDir,
        string? persistentDataPath,
        IPathIdentityResolver? resolver,
        out string normalizedDir,
        out (string Path, PathIdentity Identity) tempRoot,
        out string error
    )
    {
        normalizedDir = string.Empty;
        tempRoot = (string.Empty, default);
        if (
            !TryBuildContext(
                requestedDir,
                persistentDataPath,
                resolver,
                out ValidationContext ctx,
                out error
            )
        )
        {
            return false;
        }

        if (PathsOverlap(ctx.NormRequested, ctx.NormPersistent, ctx.Comparison))
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': overlaps Application.persistentDataPath ('{ctx.Persistent}').";
            return false;
        }

        if (!ValidateTempRootAndFreshness(ctx, out string matchedTempRoot, out error))
        {
            return false;
        }

        if (
            !ValidatePhysicalIdentities(
                ctx,
                matchedTempRoot,
                out PathIdentity tempRootId,
                out error
            )
        )
        {
            return false;
        }

        normalizedDir = ctx.EffectiveRequested;
        tempRoot = (matchedTempRoot, tempRootId);
        error = string.Empty;
        return true;
    }

    private static bool TryBuildContext(
        string? requestedDir,
        string? persistentDataPath,
        IPathIdentityResolver? resolver,
        out ValidationContext ctx,
        out string error
    )
    {
        ctx = default;
        if (resolver == null)
        {
            error = "Refusing -hsModSaveDir: missing OS path identity resolver.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(requestedDir))
        {
            error =
                "Refusing to run smoke/verification without explicit -hsModSaveDir <disposable_dir>.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(persistentDataPath))
        {
            error =
                "Refusing -hsModSaveDir: Application.persistentDataPath is empty; cannot verify isolation.";
            return false;
        }

        string requested = requestedDir.Trim();
        string persistent = persistentDataPath.Trim();
        if (!ValidateSyntax(requested, persistent, out bool isWindows, out error))
        {
            return false;
        }

        ctx = new ValidationContext(requested, persistent, isWindows, resolver);
        error = string.Empty;
        return true;
    }

    private static bool ValidateSyntax(
        string requested,
        string persistent,
        out bool isWindowsStyle,
        out string error
    )
    {
        isWindowsStyle = false;
        if (ContainsControlChar(requested) || ContainsControlChar(persistent))
        {
            error = "Refusing -hsModSaveDir: path contains invalid control characters.";
            return false;
        }

        bool persistentWindows = IsWindowsDriveRooted(persistent);
        bool persistentPosix = IsPosixRooted(persistent);
        if (!persistentWindows && !persistentPosix)
        {
            error =
                $"Refusing -hsModSaveDir: Application.persistentDataPath '{persistent}' is not fully qualified.";
            return false;
        }

        isWindowsStyle = persistentWindows;
        bool requestedValid = isWindowsStyle
            ? IsWindowsDriveRooted(requested)
            : IsPosixRooted(requested);
        if (!requestedValid)
        {
            error =
                $"Refusing -hsModSaveDir '{requested}': path must be fully qualified ({(isWindowsStyle ? "drive-rooted like Z:\\..." : "POSIX-rooted like /...")}) and never drive-relative.";
            return false;
        }

        if (!isWindowsStyle && requested.Contains('\\', StringComparison.Ordinal))
        {
            error =
                $"Refusing -hsModSaveDir '{requested}': backslashes are forbidden in POSIX paths.";
            return false;
        }

        if (HasParentTraversalSegment(requested, isWindowsStyle))
        {
            error =
                $"Refusing -hsModSaveDir '{requested}': path traversal ('..') segments are forbidden.";
            return false;
        }

        string normRequested = NormalizePath(requested, isWindowsStyle);
        if (IsRootPath(normRequested, isWindowsStyle))
        {
            error = $"Refusing -hsModSaveDir '{requested}': root directory is forbidden.";
            return false;
        }

        if (
            ContainsForbiddenSidecarToken(requested) || ContainsForbiddenSidecarToken(normRequested)
        )
        {
            error =
                $"Refusing -hsModSaveDir '{requested}': path must not contain '{ForbiddenSidecarToken}' because shipping sidecar save builders rewrite that substring across the entire path.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool ValidateTempRootAndFreshness(
        ValidationContext ctx,
        out string matchedTempRoot,
        out string error
    )
    {
        if (
            !TryMatchAllowedTempRoot(
                ctx,
                out matchedTempRoot,
                out string matchedNormRoot,
                out error
            )
        )
        {
            return false;
        }

        string leafName = GetLeafSegment(ctx.NormRequested);
        if (!leafName.StartsWith(DisposableDirPrefix, ctx.Comparison))
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': directory name '{leafName}' must start with '{DisposableDirPrefix}'.";
            return false;
        }

        if (!VerifyNoLinksBelowRoot(ctx, matchedNormRoot, out error))
        {
            return false;
        }

        DisposableDirectoryState state = ctx.Resolver.InspectDisposableDirectory(
            ctx.EffectiveRequested,
            DisposableMarkerFileName
        );
        if (state != DisposableDirectoryState.FreshDisposable)
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': directory must already exist as a fresh disposable directory containing only '{DisposableMarkerFileName}' (state={state}).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryMatchAllowedTempRoot(
        ValidationContext ctx,
        out string matchedTempRoot,
        out string matchedNormRoot,
        out string error
    )
    {
        matchedTempRoot = string.Empty;
        matchedNormRoot = string.Empty;
        IReadOnlyList<string> tempRoots = ctx.Resolver.GetAllowedTempRoots();
        if (tempRoots == null || tempRoots.Count == 0)
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': no controlled temporary roots could be resolved.";
            return false;
        }

        for (int i = 0; i < tempRoots.Count; i++)
        {
            string? rawRoot = tempRoots[i];
            if (string.IsNullOrWhiteSpace(rawRoot))
            {
                continue;
            }

            string candidateRoot = rawRoot.Trim();
            bool rootMatchesStyle = ctx.IsWindows
                ? IsWindowsDriveRooted(candidateRoot)
                : IsPosixRooted(candidateRoot);
            if (!rootMatchesStyle)
            {
                continue;
            }

            string normRoot = NormalizePath(candidateRoot, ctx.IsWindows);
            if (IsStrictDescendant(ctx.NormRequested, normRoot, ctx.Comparison))
            {
                matchedTempRoot = ToOsPath(normRoot, ctx.IsWindows);
                matchedNormRoot = normRoot;
                error = string.Empty;
                return true;
            }
        }

        error =
            $"Refusing -hsModSaveDir '{ctx.Requested}': path must reside under a controlled temporary root.";
        return false;
    }

    private static bool ValidatePhysicalIdentities(
        ValidationContext ctx,
        string matchedTempRoot,
        out PathIdentity tempRootId,
        out string error
    )
    {
        tempRootId = default;
        if (
            !TryResolveAncestorChain(
                ctx.NormRequested,
                ctx.Requested,
                ctx.IsWindows,
                ctx.Resolver,
                requireLeafExists: true,
                out List<PathIdentity> candidateChain,
                out string _,
                out error
            )
        )
        {
            return false;
        }

        if (ContainsForbiddenSidecarToken(candidateChain[0].CanonicalPath))
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': resolved canonical path '{candidateChain[0].CanonicalPath}' must not contain '{ForbiddenSidecarToken}'.";
            return false;
        }

        if (
            !VerifyTempRootAncestry(ctx, matchedTempRoot, candidateChain, out tempRootId, out error)
        )
        {
            return false;
        }

        if (
            !TryResolveAncestorChain(
                ctx.NormPersistent,
                ctx.Persistent,
                ctx.IsWindows,
                ctx.Resolver,
                requireLeafExists: false,
                out List<PathIdentity> persistentChain,
                out string missingPersistentSuffix,
                out error
            )
        )
        {
            return false;
        }

        return CheckDisjointIdentities(
            ctx,
            candidateChain,
            persistentChain,
            missingPersistentSuffix,
            out error
        );
    }

    private static bool VerifyTempRootAncestry(
        ValidationContext ctx,
        string matchedTempRoot,
        List<PathIdentity> candidateChain,
        out PathIdentity tempRootId,
        out string error
    )
    {
        if (
            !ctx.Resolver.TryResolveIdentity(matchedTempRoot, out tempRootId)
            || !IsValidIdentity(tempRootId)
        )
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': could not resolve physical identity of temporary root '{matchedTempRoot}'.";
            return false;
        }

        if (IdentitiesMatch(candidateChain[0], tempRootId, ctx.Comparison))
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': resolves to temporary root '{matchedTempRoot}' itself.";
            return false;
        }

        for (int i = 1; i < candidateChain.Count; i++)
        {
            if (IdentitiesMatch(candidateChain[i], tempRootId, ctx.Comparison))
            {
                error = string.Empty;
                return true;
            }
        }

        error =
            $"Refusing -hsModSaveDir '{ctx.Requested}': resolved physical ancestry does not descend from temporary root '{matchedTempRoot}'.";
        return false;
    }

    private static bool CheckDisjointIdentities(
        ValidationContext ctx,
        List<PathIdentity> candidateChain,
        List<PathIdentity> persistentChain,
        string missingPersistentSuffix,
        out string error
    )
    {
        PathIdentity candidateId = candidateChain[0];
        PathIdentity persistentAnchor = persistentChain[0];

        for (int i = 0; i < persistentChain.Count; i++)
        {
            if (IdentitiesMatch(candidateId, persistentChain[i], ctx.Comparison))
            {
                error =
                    $"Refusing -hsModSaveDir '{ctx.Requested}': physical identity matches or encloses Application.persistentDataPath ('{ctx.Persistent}').";
                return false;
            }
        }

        if (missingPersistentSuffix.Length == 0)
        {
            for (int i = 0; i < candidateChain.Count; i++)
            {
                if (IdentitiesMatch(candidateChain[i], persistentAnchor, ctx.Comparison))
                {
                    error =
                        $"Refusing -hsModSaveDir '{ctx.Requested}': physical identity aliases or descends from Application.persistentDataPath ('{ctx.Persistent}').";
                    return false;
                }
            }
        }

        string candidateCanonical = NormalizeCanonical(candidateId.CanonicalPath, ctx.IsWindows);
        string persistentCanonical = NormalizeCanonical(
            persistentAnchor.CanonicalPath,
            ctx.IsWindows
        );
        if (missingPersistentSuffix.Length > 0)
        {
            persistentCanonical = AppendSuffix(persistentCanonical, missingPersistentSuffix);
        }

        StringComparison canonicalComparison =
            candidateCanonical.StartsWith('/') && persistentCanonical.StartsWith('/')
                ? StringComparison.Ordinal
                : ctx.Comparison;

        if (PathsOverlap(candidateCanonical, persistentCanonical, canonicalComparison))
        {
            error =
                $"Refusing -hsModSaveDir '{ctx.Requested}': canonical path '{candidateCanonical}' overlaps Application.persistentDataPath ('{persistentCanonical}').";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryResolveAncestorChain(
        string normalizedPath,
        string displayPath,
        bool isWindowsStyle,
        IPathIdentityResolver resolver,
        bool requireLeafExists,
        out List<PathIdentity> chain,
        out string missingSuffix,
        out string error
    )
    {
        chain = new List<PathIdentity>(8);
        if (
            !FindNearestExistingPath(
                normalizedPath,
                displayPath,
                isWindowsStyle,
                resolver,
                requireLeafExists,
                out string current,
                out missingSuffix,
                out error
            )
        )
        {
            return false;
        }

        while (current.Length > 0)
        {
            string osPath = ToOsPath(current, isWindowsStyle);
            if (!resolver.TryResolveIdentity(osPath, out PathIdentity id) || !IsValidIdentity(id))
            {
                error =
                    $"Refusing -hsModSaveDir '{displayPath}': could not resolve physical identity for existing path '{osPath}'.";
                return false;
            }

            chain.Add(id);
            if (IsRootPath(current, isWindowsStyle))
            {
                break;
            }

            current = GetParentNormalized(current, isWindowsStyle);
        }

        error = string.Empty;
        return chain.Count > 0;
    }

    private static bool FindNearestExistingPath(
        string normalizedPath,
        string displayPath,
        bool isWindowsStyle,
        IPathIdentityResolver resolver,
        bool requireLeafExists,
        out string existingNormalized,
        out string missingSuffix,
        out string error
    )
    {
        existingNormalized = string.Empty;
        missingSuffix = string.Empty;
        string current = normalizedPath;
        var missingParts = new List<string>();

        while (current.Length > 0)
        {
            string osPath = ToOsPath(current, isWindowsStyle);
            PathProbeKind probe = resolver.ProbePath(osPath);
            if (probe == PathProbeKind.Directory)
            {
                existingNormalized = current;
                if (missingParts.Count > 0)
                {
                    missingParts.Reverse();
                    missingSuffix = string.Join("/", missingParts);
                }

                error = string.Empty;
                return true;
            }

            if (probe == PathProbeKind.NotDirectory)
            {
                error =
                    $"Refusing -hsModSaveDir '{displayPath}': existing path '{osPath}' is not a directory.";
                return false;
            }

            if (probe != PathProbeKind.NotFound)
            {
                error =
                    $"Refusing -hsModSaveDir '{displayPath}': could not reliably probe path '{osPath}' (probe={probe}).";
                return false;
            }

            if (requireLeafExists)
            {
                error =
                    $"Refusing -hsModSaveDir '{displayPath}': directory does not exist on disk.";
                return false;
            }

            if (IsRootPath(current, isWindowsStyle))
            {
                break;
            }

            missingParts.Add(GetLeafSegment(current));
            current = GetParentNormalized(current, isWindowsStyle);
        }

        error =
            $"Refusing -hsModSaveDir '{displayPath}': could not resolve any existing ancestor for '{displayPath}'.";
        return false;
    }

    private static bool VerifyNoLinksBelowRoot(
        ValidationContext ctx,
        string matchedNormRoot,
        out string error
    )
    {
        string current = ctx.NormRequested;
        while (
            current.Length > 0
            && !string.Equals(current, matchedNormRoot, ctx.Comparison)
            && !IsRootPath(current, ctx.IsWindows)
        )
        {
            string osPath = ToOsPath(current, ctx.IsWindows);
            LinkProbeKind linkProbe = ctx.Resolver.ProbeLink(osPath);
            if (linkProbe != LinkProbeKind.NotLink)
            {
                error =
                    $"Refusing -hsModSaveDir '{ctx.Requested}': path segment '{osPath}' failed link verification (probe={linkProbe}).";
                return false;
            }

            current = GetParentNormalized(current, ctx.IsWindows);
        }

        error = string.Empty;
        return true;
    }

    private static bool IsValidIdentity(PathIdentity id) =>
        id.HasFileId && !string.IsNullOrWhiteSpace(id.CanonicalPath);

    private static bool IdentitiesMatch(
        PathIdentity left,
        PathIdentity right,
        StringComparison pathComparison
    )
    {
        if (left.Equals(right))
        {
            return true;
        }

        string leftCanon = NormalizeCanonical(left.CanonicalPath, isWindowsStyle: false);
        string rightCanon = NormalizeCanonical(right.CanonicalPath, isWindowsStyle: false);
        if (leftCanon.Length == 0 || rightCanon.Length == 0)
        {
            return false;
        }

        StringComparison comparison =
            leftCanon.StartsWith('/') && rightCanon.StartsWith('/')
                ? StringComparison.Ordinal
                : pathComparison;
        return string.Equals(leftCanon, rightCanon, comparison);
    }

    private static bool ContainsForbiddenSidecarToken(string value) =>
        value.Contains(ForbiddenSidecarToken, StringComparison.OrdinalIgnoreCase);

    private static bool ContainsControlChar(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsWindowsDriveRooted(string path) =>
        path.Length >= 3
        && IsAsciiLetter(path[0])
        && path[1] == ':'
        && (path[2] == '\\' || path[2] == '/');

    private static bool IsPosixRooted(string path) =>
        path.Length >= 1 && path[0] == '/' && !path.StartsWith("//", StringComparison.Ordinal);

    private static bool HasParentTraversalSegment(string path, bool isWindowsStyle)
    {
        string[] parts = isWindowsStyle ? path.Split('/', '\\') : path.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            if (string.Equals(parts[i], "..", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeCanonical(string canonicalPath, bool isWindowsStyle)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath))
        {
            return string.Empty;
        }

        string trimmed = canonicalPath.Trim();
        bool windows =
            !trimmed.StartsWith('/') && (IsWindowsDriveRooted(trimmed) || isWindowsStyle);
        return NormalizePath(trimmed, windows);
    }

    private static string NormalizePath(string path, bool isWindowsStyle)
    {
        string unified = isWindowsStyle ? path.Replace('\\', '/') : path;
        while (unified.Contains("//", StringComparison.Ordinal))
        {
            unified = unified.Replace("//", "/", StringComparison.Ordinal);
        }

        string[] segments = unified.Split('/');
        var stack = new string[segments.Length];
        int depth = 0;
        bool hasLeadingSlash = !isWindowsStyle && unified.StartsWith('/');

        for (int i = hasLeadingSlash ? 1 : 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length == 0 || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(segment, "..", StringComparison.Ordinal))
            {
                if (depth > 0 && !IsDriveSegment(stack[depth - 1]))
                {
                    depth--;
                }

                continue;
            }

            stack[depth++] = segment;
        }

        if (hasLeadingSlash)
        {
            return depth == 0 ? "/" : "/" + string.Join("/", stack, 0, depth);
        }

        return depth == 1 && IsDriveSegment(stack[0])
            ? stack[0] + "/"
            : string.Join("/", stack, 0, depth);
    }

    private static bool IsRootPath(string normalized, bool isWindowsStyle) =>
        isWindowsStyle
            ? normalized.Length == 3 && IsDriveSegment(normalized.Substring(0, 2))
            : string.Equals(normalized, "/", StringComparison.Ordinal);

    private static string GetParentNormalized(string normalized, bool isWindowsStyle)
    {
        if (IsRootPath(normalized, isWindowsStyle))
        {
            return string.Empty;
        }

        int lastSlash = normalized.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return string.Empty;
        }

        if (!isWindowsStyle && lastSlash == 0)
        {
            return "/";
        }

        string parent = normalized.Substring(0, lastSlash);
        return isWindowsStyle && IsDriveSegment(parent) ? parent + "/" : parent;
    }

    private static string GetLeafSegment(string normalized)
    {
        string trimmed = normalized.TrimEnd('/');
        int lastSlash = trimmed.LastIndexOf('/');
        return lastSlash >= 0 ? trimmed.Substring(lastSlash + 1) : trimmed;
    }

    private static string ToOsPath(string normalized, bool isWindowsStyle) =>
        isWindowsStyle ? normalized.Replace('/', '\\') : normalized;

    private static string AppendSuffix(string baseNormalized, string suffix) =>
        baseNormalized.EndsWith('/') ? baseNormalized + suffix : baseNormalized + "/" + suffix;

    private static bool IsStrictDescendant(
        string candidate,
        string root,
        StringComparison comparison
    )
    {
        if (string.Equals(candidate, root, comparison))
        {
            return false;
        }

        string prefix = root.EndsWith('/') ? root : root + "/";
        return candidate.StartsWith(prefix, comparison);
    }

    private static bool PathsOverlap(string first, string second, StringComparison comparison)
    {
        if (string.Equals(first, second, comparison))
        {
            return true;
        }

        string firstPrefix = first.EndsWith('/') ? first : first + "/";
        string secondPrefix = second.EndsWith('/') ? second : second + "/";
        return first.StartsWith(secondPrefix, comparison)
            || second.StartsWith(firstPrefix, comparison);
    }

    private static bool IsDriveSegment(string segment) =>
        segment.Length == 2 && IsAsciiLetter(segment[0]) && segment[1] == ':';

    [StructLayout(LayoutKind.Auto)]
    private readonly struct ValidationContext
    {
        internal ValidationContext(
            string requested,
            string persistent,
            bool isWindows,
            IPathIdentityResolver resolver
        )
        {
            Requested = requested;
            Persistent = persistent;
            IsWindows = isWindows;
            Comparison = isWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            NormRequested = NormalizePath(requested, isWindows);
            NormPersistent = NormalizePath(persistent, isWindows);
            EffectiveRequested = ToOsPath(NormRequested, isWindows);
            Resolver = resolver;
        }

        internal string Requested { get; }

        internal string Persistent { get; }

        internal bool IsWindows { get; }

        internal StringComparison Comparison { get; }

        internal string NormRequested { get; }

        internal string NormPersistent { get; }

        internal string EffectiveRequested { get; }

        internal IPathIdentityResolver Resolver { get; }
    }
}
