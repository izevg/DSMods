using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using DojinshiShop.ModsBase.Runtime.Isolation;
using Mono.Cecil;

namespace DojinshiShop.ModsBase.Runtime.Hosting;

internal static class AssemblyPreflight
{
    private const string DomainStamp = "DojinshiShop.Package.DomainSha256";
    private static StringComparison PathComparison =>
        Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    internal static Assembly VerifyPackage(
        Assembly entry,
        string pluginRoot,
        string entryName,
        string version,
        string domainName
    )
    {
        var entryIdentity = new AssemblyName(
            $"{entryName}, Version={version}.0, Culture=neutral, PublicKeyToken=null"
        );
        var domainIdentity = new AssemblyName(
            $"{domainName}, Version={version}.0, Culture=neutral, PublicKeyToken=null"
        );
        string entryPath = CanonicalFile(entry.Location);
        string domainPath = CanonicalFile(
            Path.Combine(Path.GetDirectoryName(entryPath)!, domainName + ".dll")
        );

        if (!string.Equals(Path.GetFileName(entryPath), entryName + ".dll", PathComparison))
        {
            throw new FileLoadException(
                $"Selected entry '{entryName}' has the wrong filename.",
                entryPath
            );
        }

        RequireUniqueInstall(pluginRoot, entryName, entryPath, domainName, domainPath);
        VerifyLoaded(entry, entryIdentity, entryPath);
        string? stamp = entry
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(static attribute =>
                string.Equals(attribute.Key, DomainStamp, StringComparison.Ordinal)
            )
            ?.Value;
        VerifyStamp(domainPath, stamp);

        // Follow the binding BepInEx and the CLR will actually use at the typed call site.
        Assembly domain = Assembly.Load(domainIdentity);
        VerifyLoaded(domain, domainIdentity, domainPath);
        VerifyStamp(domainPath, stamp);
        return domain;
    }

    internal static void VerifySelected(Assembly assembly, string selectedPath) =>
        VerifyLoaded(assembly, assembly.GetName(), CanonicalFile(selectedPath));

    private static void VerifyLoaded(Assembly assembly, AssemblyName expected, string path)
    {
        using ModuleDefinition file = ModuleDefinition.ReadModule(path);
        bool matches =
            string.Equals(assembly.FullName, expected.FullName, StringComparison.Ordinal)
            && string.Equals(
                AssemblyName.GetAssemblyName(path).FullName,
                expected.FullName,
                StringComparison.Ordinal
            )
            && string.Equals(CanonicalFile(assembly.Location), path, PathComparison)
            && assembly.ManifestModule.ModuleVersionId == file.Mvid;
        if (!matches)
        {
            throw new FileLoadException(
                $"Conflicting assembly identity or MVID for '{expected.Name}'. Restart with a clean plugin tree.",
                path
            );
        }

        Assembly[] loaded = AppDomain
            .CurrentDomain.GetAssemblies()
            .Where(candidate =>
                string.Equals(
                    candidate.GetName().Name,
                    expected.Name,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            .ToArray();
        if (loaded.Length != 1 || !ReferenceEquals(loaded[0], assembly))
        {
            throw new FileLoadException(
                $"Conflicting preloaded copies of '{expected.Name}'. Restart with a clean plugin tree.",
                path
            );
        }
    }

    private static void VerifyStamp(string domainPath, string? stamp)
    {
        using var sha = SHA256.Create();
        using FileStream stream = File.OpenRead(domainPath);
        string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        if (!string.Equals(hash, stamp, StringComparison.OrdinalIgnoreCase))
        {
            throw new FileLoadException(
                "The Domain DLL does not match the selected entry build.",
                domainPath
            );
        }
    }

    private static void RequireUniqueInstall(
        string root,
        string entryName,
        string entryPath,
        string domainName,
        string domainPath
    )
    {
        var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [entryName] = entryPath,
            [domainName] = domainPath,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in EnumeratePlugins(CanonicalDirectory(root)))
        {
            string? name = ReadCandidateName(path);
            if (
                name is not null
                && expected.TryGetValue(name, out string required)
                && (!string.Equals(path, required, PathComparison) || !seen.Add(name))
            )
            {
                throw new FileLoadException(
                    $"Duplicate or misplaced plugin assembly '{name}'.",
                    path
                );
            }
        }

        if (seen.Count != expected.Count)
        {
            throw new FileNotFoundException(
                "The selected entry and its Domain DLL must be in the installed plugin tree."
            );
        }
    }

    private static string? ReadCandidateName(string path)
    {
        try
        {
            return AssemblyName.GetAssemblyName(path).Name;
        }
        catch (BadImageFormatException)
        {
            // Native DLLs can live in the plugin tree, but cannot participate in managed binding.
            return null;
        }
    }

    private static IEnumerable<string> EnumeratePlugins(string root)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(root))
        {
            FileAttributes attributes = File.GetAttributes(path);
            bool directory = attributes.HasFlag(FileAttributes.Directory);
            bool dll = string.Equals(
                Path.GetExtension(path),
                ".dll",
                StringComparison.OrdinalIgnoreCase
            );
            if ((directory || dll) && attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"Linked plugin path '{path}' makes discovery ambiguous.");
            }

            if (directory)
            {
                foreach (string child in EnumeratePlugins(path))
                {
                    yield return child;
                }
            }
            else if (dll)
            {
                yield return path;
            }
        }
    }

    private static string CanonicalFile(string path)
    {
        string full = RequireAbsolute(path);
        if (File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException($"Linked plugin path '{full}' makes discovery ambiguous.");
        }

        return Path.Combine(
            CanonicalDirectory(Path.GetDirectoryName(full)!),
            Path.GetFileName(full)
        );
    }

    private static string CanonicalDirectory(string path)
    {
        string full = RequireAbsolute(path);
        string canonical = NativePath.ResolveCanonicalDirectory(full);
        if (canonical.Length == 0)
        {
            throw new IOException($"Cannot resolve plugin directory '{full}'.");
        }

        return canonical;
    }

    private static string RequireAbsolute(string path) =>
        Path.IsPathFullyQualified(path)
            ? Path.GetFullPath(path)
            : throw new IOException($"Plugin path '{path}' is not absolute.");
}
