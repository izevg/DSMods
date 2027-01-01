using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using Hshop.Game.Cleaning;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Usage: ShippingMono.Runner <case> <refs> <fake-game-root>");
            return 2;
        }

        try
        {
            LoaderCases.Configure(args[2], args[1]);
            VerifyShippingInputs(args[1]);
            string name = args[0];
            if (name == "prepare-mono-fixture")
            {
                MonoGameFixture.Prepare(args[1], args[2]);
            }
            else if (name == "patch-zero-day-modules")
            {
                ZeroDayPatchCases.InstallAllModules(args[1], args[2]);
            }
            else if (name.StartsWith("patch-", StringComparison.Ordinal))
            {
                RunPatchCase(name);
            }
            else if (name.StartsWith("host-", StringComparison.Ordinal))
            {
                RunHostCase(name, args[2]);
            }
            else if (name == "probe-protocol-prefix")
            {
                ProbeCases.RequireShippingProtocolPrefix();
            }
            else
            {
                LoaderCases.Run(name, args[2]);
            }

            Console.WriteLine($"MONO_PASS {name}");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunPatchCase(string name) => PatchCases.Run(name);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunHostCase(string name, string root) => HostCases.Run(name, root);

    private static void VerifyShippingInputs(string refs)
    {
        Require(Type.GetType("Mono.Runtime") != null, "Mono host");
        Require(
            typeof(Harmony).Assembly.GetName().Version == new Version(2, 9, 0, 0),
            "Harmony 2.9.0.0"
        );
        VerifyPath(typeof(Harmony).Assembly, refs, "BepInEx/core/0Harmony.dll");
        VerifyPath(typeof(Paths).Assembly, refs, "BepInEx/core/BepInEx.dll");
        VerifyPath(
            typeof(Mono.Cecil.ModuleDefinition).Assembly,
            refs,
            "BepInEx/core/Mono.Cecil.dll"
        );
        VerifyPath(typeof(RobotVac).Assembly, refs, "Managed/Hshop.Game.Cleaning.dll");
    }

    internal static void VerifyPath(Assembly assembly, string root, string relativePath) =>
        Require(
            string.Equals(
                assembly.Location,
                Path.Combine(root, relativePath),
                StringComparison.Ordinal
            ),
            $"shipping location for {relativePath}: {assembly.Location}"
        );

    internal static void Require(bool condition, string detail)
    {
        if (!condition)
        {
            throw new InvalidOperationException(detail);
        }
    }
}
