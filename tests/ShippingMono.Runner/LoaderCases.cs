using System;
using System.IO;
using System.Reflection;
using BepInEx;
using Mono.Cecil;

internal static class LoaderCases
{
    private const string BaseEntry = "DojinshiShop.ModsBase.Runtime";
    private const string BaseDomain = "DojinshiShop.ModsBase.Domain";
    private const string ZeroEntry = "DojinshiShop.ZeroDay";
    private const string ZeroDomain = "DojinshiShop.ZeroDay.Domain";
    private const BindingFlags Static =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Configure(string root, string refs)
    {
        string patches = Path.Combine(root, "BepInEx");
        MethodInfo set = typeof(Paths).GetMethod("SetExecutablePath", Static);
        set.Invoke(
            null,
            [
                Path.Combine(root, "FakePlayer.exe"),
                patches,
                Path.Combine(refs, "Managed"),
                Array.Empty<string>(),
            ]
        );

        Assembly preloader = Assembly.Load("BepInEx.Preloader");
        Program.VerifyPath(preloader, refs, "BepInEx/core/BepInEx.Preloader.dll");
        MethodInfo localResolve = preloader
            .GetType("BepInEx.Preloader.PreloaderRunner", throwOnError: true)
            .GetMethod("LocalResolve", Static);
        AppDomain.CurrentDomain.AssemblyResolve += (ResolveEventHandler)
            Delegate.CreateDelegate(typeof(ResolveEventHandler), localResolve);
    }

    internal static void Run(string name, string root)
    {
        string plugins = Path.Combine(root, "BepInEx", "plugins");
        string nested = Path.Combine(plugins, "nested");
        string basePath = PluginPath(nested, "Base", BaseEntry);
        string domainPath = PluginPath(nested, "Base", BaseDomain);
        string zeroPath = PluginPath(nested, "ZeroDay", ZeroEntry);
        switch (name)
        {
            case "loader-base-only":
                Verify(Assembly.LoadFile(basePath), plugins, BaseEntry, "0.1.0", BaseDomain);
                return;
            case "loader-base-first":
            case "loader-linked-parent":
                VerifyPair(Assembly.LoadFile(basePath), Assembly.LoadFile(zeroPath), plugins);
                return;
            case "loader-linked-subdirectory":
            case "loader-linked-domain":
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(basePath),
                            plugins,
                            BaseEntry,
                            "0.1.0",
                            BaseDomain
                        ),
                    typeof(IOException)
                );
                return;
            case "loader-zero-first":
                Assembly zero = Assembly.LoadFile(zeroPath);
                VerifyPair(Assembly.LoadFile(basePath), zero, plugins);
                return;
            case "loader-missing-base":
                Reject(() => Assembly.Load(BaseEntry), typeof(FileNotFoundException));
                return;
            case "loader-missing-zero":
                Verify(Assembly.LoadFile(basePath), plugins, BaseEntry, "0.1.0", BaseDomain);
                Reject(() => Assembly.Load(ZeroEntry), typeof(FileNotFoundException));
                return;
            case "loader-missing-base-domain":
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(basePath),
                            plugins,
                            BaseEntry,
                            "0.1.0",
                            BaseDomain
                        ),
                    typeof(FileNotFoundException)
                );
                return;
            case "loader-missing-zero-domain":
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(zeroPath),
                            plugins,
                            ZeroEntry,
                            "0.1.0",
                            ZeroDomain
                        ),
                    typeof(FileNotFoundException)
                );
                return;
            case "loader-duplicate":
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(basePath),
                            plugins,
                            BaseEntry,
                            "0.1.0",
                            BaseDomain
                        ),
                    typeof(FileLoadException)
                );
                return;
            case "loader-mixed":
                RewriteMvid(domainPath);
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(basePath),
                            plugins,
                            BaseEntry,
                            "0.1.0",
                            BaseDomain
                        ),
                    typeof(FileLoadException)
                );
                return;
            case "loader-stale-preload":
                string stale = Path.Combine(root, BaseDomain + ".dll");
                RewriteMvid(stale);
                Assembly.LoadFile(stale);
                Reject(
                    () =>
                        Verify(
                            Assembly.LoadFile(basePath),
                            plugins,
                            BaseEntry,
                            "0.1.0",
                            BaseDomain
                        ),
                    typeof(FileLoadException)
                );
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown loader case");
        }
    }

    private static void VerifyPair(Assembly @base, Assembly zero, string plugins)
    {
        Verify(@base, plugins, BaseEntry, "0.1.0", BaseDomain);
        Verify(zero, plugins, ZeroEntry, "0.1.0", ZeroDomain);
    }

    private static void Verify(
        Assembly entry,
        string plugins,
        string entryName,
        string version,
        string domain
    )
    {
        Assembly sdk = string.Equals(entryName, BaseEntry, StringComparison.Ordinal)
            ? entry
            : Assembly.Load(BaseEntry);
        MethodInfo verify = sdk.GetType(
                "DojinshiShop.ModsBase.Runtime.Hosting.AssemblyPreflight",
                throwOnError: true
            )
            .GetMethod("VerifyPackage", Static);
        var bound = (Assembly)verify.Invoke(null, [entry, plugins, entryName, version, domain]);
        Program.VerifyPath(bound, Path.GetDirectoryName(entry.Location), domain + ".dll");
    }

    private static void RewriteMvid(string file)
    {
        string next = file + ".replacement";
        using (var module = ModuleDefinition.ReadModule(file))
        {
            module.Mvid = Guid.NewGuid();
            module.Write(next);
        }
        File.Delete(file);
        File.Move(next, file);
    }

    private static string PluginPath(string plugins, string folder, string name) =>
        Path.Combine(plugins, folder, name + ".dll");

    private static void Reject(Action test, Type expected)
    {
        Exception actual = null;
        try
        {
            test();
        }
        catch (TargetInvocationException error)
        {
            actual = error.InnerException;
        }
        catch (FileNotFoundException error)
        {
            actual = error;
        }

        Program.Require(actual?.GetType() == expected, $"Expected {expected.Name}, got {actual}");
    }
}
