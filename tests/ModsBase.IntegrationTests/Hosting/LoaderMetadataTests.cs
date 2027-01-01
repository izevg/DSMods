using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using DojinshiShop.ModsBase.IntegrationTests.Architecture;
using DojinshiShop.ModsBase.Runtime.Hosting;
using Mono.Cecil;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting;

public sealed class LoaderMetadataTests
{
    private const string BaseGuid = "com.dojinshishop.modsbase";

    [Theory]
    [InlineData(
        AssemblyDependencyTests.BaseRuntime,
        "ModsBasePlugin",
        BaseGuid,
        "DojinshiShop ModsBase",
        "0.1.0"
    )]
    [InlineData(
        AssemblyDependencyTests.ZeroDayPlugin,
        "ZeroDayPlugin",
        "com.dojinshishop.zeroday",
        "DojinshiShop ZeroDay",
        "0.1.0"
    )]
    public void LoaderDiscoversOnePluginWithTheDeclaredPackageIdentity(
        string assemblyName,
        string entry,
        string pluginGuid,
        string display,
        string version
    )
    {
        using var assembly = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(assemblyName)
        );

        TypeDefinition plugin = Assert.Single(assembly.MainModule.Types, IsEntry);

        Assert.Equal(entry, plugin.Name);
        Assert.True(plugin.IsPublic && !plugin.IsAbstract);
        Assert.Equal(version, DeclaredVersion(assemblyName));
        Assert.Equal(
            [pluginGuid, display, version],
            AttributeArguments(plugin, "BepInEx.BepInPlugin")
        );
        Assert.All(plugin.Fields, field => Assert.StartsWith("System.", field.FieldType.FullName));
    }

    [Fact]
    public void ZeroDayRequiresTheOldestSupportedSdk()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayPlugin)
        );

        TypeDefinition plugin = Assert.Single(assembly.MainModule.Types, IsEntry);

        Assert.Equal([BaseGuid, "0.1.0"], AttributeArguments(plugin, "BepInEx.BepInDependency"));
    }

    [Theory]
    [InlineData(AssemblyDependencyTests.BaseDomain)]
    [InlineData(AssemblyDependencyTests.ZeroDayDomain)]
    public void DomainDllHasNoLoaderEntry(string name)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(AssemblyDependencyTests.Output(name));

        TypeDefinition[] plugins = assembly.MainModule.Types.Where(IsEntry).ToArray();

        Assert.Empty(plugins);
    }

    [Theory]
    [InlineData("0.0.9", false)]
    [InlineData("0.1.0", true)]
    [InlineData("0.1.9", true)]
    [InlineData("0.2.0", false)]
    [InlineData("1.0.0", false)]
    public void SdkUsesTheHalfOpenVersionWindow(string sdk, bool expected)
    {
        var version = new Version(sdk);

        bool accepted = ModsBaseHost.AcceptsVersion(version, "0.1.0", "0.2.0");

        Assert.Equal(expected, accepted);
    }

    private static string DeclaredVersion(string assemblyName)
    {
        var props = XElement.Load(
            Path.Combine(AssemblyDependencyTests.RepositoryRoot, "build", "version.props")
        );
        string key = string.Equals(
            assemblyName,
            AssemblyDependencyTests.BaseRuntime,
            StringComparison.Ordinal
        )
            ? "ModsBaseVersion"
            : "ZeroDayVersion";
        return props.Descendants(key).Single().Value;
    }

    private static bool IsEntry(TypeDefinition type) =>
        string.Equals(type.BaseType?.FullName, "BepInEx.BaseUnityPlugin", StringComparison.Ordinal);

    private static string[] AttributeArguments(TypeDefinition type, string name) =>
        type
            .CustomAttributes.Single(attribute =>
                string.Equals(attribute.AttributeType.FullName, name, StringComparison.Ordinal)
            )
            .ConstructorArguments.Select(static argument => (string)argument.Value)
            .ToArray();
}
