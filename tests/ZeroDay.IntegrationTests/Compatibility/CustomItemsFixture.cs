using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using DojinshiShop.ModsBase.Runtime.Patching;
using DojinshiShop.ZeroDay.Contexts.ProtonPerf;
using DojinshiShop.ZeroDay.Contexts.VisualRendering;
using HarmonyLib;
using Hshop;
using Hshop.UI.Depth;
using Mono.Cecil;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class CustomItemsFixture
{
    internal static readonly MethodInfo Refresh = AccessTools.DeclaredMethod(
        typeof(DepthPcScreen),
        "Refresh",
        [typeof(bool)]
    );
    internal static readonly MethodInfo SetLook = AccessTools.DeclaredMethod(
        typeof(Product),
        nameof(Product.SetLook),
        [typeof(int), typeof(bool), typeof(bool)]
    );

    [SuppressMessage(
        "Performance",
        "CA1812",
        Justification = "The binary lock is populated by JSON deserialization."
    )]
    internal sealed record Target(
        string Type,
        string Method,
        string ProviderType,
        string Prefix,
        string? Postfix
    );

    [SuppressMessage(
        "Performance",
        "CA1812",
        Justification = "The binary lock is populated by JSON deserialization."
    )]
    internal sealed record Contract(
        string Guid,
        string Version,
        string AssemblyVersion,
        string Sha256,
        Guid Mvid,
        string TargetBuild,
        Guid ShippingDepthUiMvid,
        int SyntheticScreen,
        Target Overlap,
        Target LookOverlap
    );

    internal static Contract ReadLock()
    {
        using Stream stream =
            typeof(CustomItemsFixture).Assembly.GetManifestResourceStream("CustomItemsLock.json")
            ?? throw new InvalidDataException("The CustomItems binary lock is missing.");
        return JsonSerializer.Deserialize<Contract>(stream)
            ?? throw new InvalidDataException("The CustomItems binary lock is empty.");
    }

    internal static string RequireLockedPath()
    {
        string? path = Environment.GetEnvironmentVariable("DOJINSHI_CUSTOMITEMS_DLL");
        if (
            string.IsNullOrWhiteSpace(path)
            || !Path.IsPathFullyQualified(path)
            || !File.Exists(path)
        )
        {
            throw new FileNotFoundException(
                "The CustomItemsReal lane requires DOJINSHI_CUSTOMITEMS_DLL to point to the locked binary.",
                path
            );
        }

        return path;
    }

    internal static Assembly LoadChecked(string path, Contract locked)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal(locked.Sha256.ToUpperInvariant(), Convert.ToHexString(SHA256.HashData(bytes)));
        Assembly assembly = Assembly.Load(bytes);
        Assert.Equal("CustomItems", assembly.GetName().Name);
        Assert.Equal(locked.Mvid, assembly.ManifestModule.ModuleVersionId);
        Assert.Equal(Version.Parse(locked.AssemblyVersion), assembly.GetName().Version);
        Type plugin = assembly.GetType("CustomItems.Plugin", throwOnError: true)!;
        CustomAttributeData attribute = Assert.Single(
            plugin.CustomAttributes,
            item => item.AttributeType == typeof(BepInPlugin)
        );
        Assert.Equal(locked.Guid, attribute.ConstructorArguments[0].Value);
        Assert.Equal(locked.Version, attribute.ConstructorArguments[2].Value);
        return assembly;
    }

    internal static PatchLease InstallFurniture(Action? activate = null)
    {
        var module = new ProtonPerfModule();
        PatchPlan original = module.CreatePatchPlan();
        var selected = new PatchPlan(original.BindAdmission);
        PatchPlan.PatchTarget target = Assert.Single(
            original.Capture(),
            item => item.Original.Equals(Refresh)
        );
        selected.Patch(
            target.Original,
            target.Prefix,
            target.Postfix,
            target.Transpiler,
            target.Finalizer
        );
        return PatchInstaller.Install(
            PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
            selected,
            _ => activate?.Invoke()
        );
    }

    internal static PatchLease InstallSetLook(Action? activate = null)
    {
        var module = new VisualRenderingModule();
        PatchPlan original = module.CreatePatchPlan();
        var selected = new PatchPlan(original.BindAdmission);
        PatchPlan.PatchTarget target = Assert.Single(
            original.Capture(),
            item => item.Original.Equals(SetLook)
        );
        selected.Patch(
            target.Original,
            target.Prefix,
            target.Postfix,
            target.Transpiler,
            target.Finalizer
        );
        return PatchInstaller.Install(
            PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
            selected,
            _ => activate?.Invoke()
        );
    }

    internal static MethodInfo CheckedCallback(Type provider, string name, Type returnType)
    {
        MethodInfo callback = AccessTools.DeclaredMethod(provider, name);
        Assert.True(callback.IsStatic);
        Assert.Equal(returnType, callback.ReturnType);
        Assert.Equal(typeof(DepthPcScreen), Assert.Single(callback.GetParameters()).ParameterType);
        return callback;
    }

    internal static MethodInfo CheckedLookCallback(Type provider, string name)
    {
        MethodInfo callback = AccessTools.DeclaredMethod(provider, name);
        Assert.True(callback.IsStatic);
        Assert.Equal(typeof(void), callback.ReturnType);
        ParameterInfo[] parameters = callback.GetParameters();
        Assert.Equal(2, parameters.Length);
        Assert.Equal(typeof(Product), parameters[0].ParameterType);
        Assert.Equal(typeof(bool).MakeByRefType(), parameters[1].ParameterType);
        return callback;
    }

    internal static void AssertInstallerNamesTarget(string path, Target target)
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path);
        TypeDefinition store = assembly.MainModule.GetType(target.ProviderType);
        MethodDefinition install = Assert.Single(
            store.Methods,
            method => string.Equals(method.Name, "Patch", StringComparison.Ordinal)
        );
        object[] operands = install.Body.Instructions.Select(code => code.Operand).ToArray();
        Assert.Contains(
            operands,
            operand =>
                operand is TypeReference type
                && string.Equals(type.FullName, target.Type, StringComparison.Ordinal)
        );
        Assert.Contains(target.Method, operands);
        Assert.Contains(target.Prefix, operands);
        if (target.Postfix is not null)
        {
            Assert.Contains(target.Postfix, operands);
        }
    }
}
