using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mono.Cecil;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Architecture;

public sealed class AssemblyDependencyTests
{
    internal const string BaseDomain = "DojinshiShop.ModsBase.Domain";
    internal const string BaseRuntime = "DojinshiShop.ModsBase.Runtime";
    internal const string ZeroDayDomain = "DojinshiShop.ZeroDay.Domain";
    internal const string ZeroDayPlugin = "DojinshiShop.ZeroDay";
    internal static string RepositoryRoot { get; } = FindRoot();

    [Theory]
    [InlineData(BaseDomain)]
    [InlineData(ZeroDayDomain, BaseDomain)]
    public void DomainAssemblyUsesOnlyItsAllowedDependencies(string name, params string[] product)
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(Output(name));

        string[] violations = DisallowedReferences(assembly, ["netstandard", .. product]);

        Assert.Equal(name, assembly.Name.Name);
        Assert.NotEmpty(assembly.MainModule.AssemblyReferences);
        Assert.Empty(violations);
    }

    [Fact]
    public void BaseRuntimeDoesNotDependOnZeroDay()
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(Output(BaseRuntime));

        string[] references = assembly
            .MainModule.AssemblyReferences.Select(reference => reference.Name)
            .ToArray();

        Assert.Contains(BaseDomain, references);
        Assert.DoesNotContain(
            references,
            name => name.StartsWith(ZeroDayPlugin, StringComparison.Ordinal)
        );
    }

    [Fact]
    public void UnusedForbiddenAssemblyReferenceIsDetected()
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(Output(BaseDomain));
        assembly.MainModule.AssemblyReferences.Add(
            new AssemblyNameReference("0Harmony", new Version(2, 9))
        );

        string[] violations = DisallowedReferences(assembly, ["netstandard"]);

        Assert.Equal(["0Harmony"], violations);
    }

    [Theory]
    [InlineData("src/ModsBase/Domain", BaseDomain)]
    [InlineData("src/Mods/ZeroDay/Domain", ZeroDayDomain, BaseDomain)]
    [InlineData("tests/ModsBase.Domain.Tests", "DojinshiShop.ModsBase.Domain.Tests", BaseDomain)]
    [InlineData("tests/ZeroDay.Tests", "DojinshiShop.ZeroDay.Tests", ZeroDayDomain)]
    public void PureProjectDeclarationsExcludeShippingRefs(
        string directory,
        string assembly,
        params string[] expectedProjects
    )
    {
        XElement project = XElement.Load(
            Path.Combine(RepositoryRoot, directory, assembly + ".csproj")
        );

        string[] directProjects = ProjectReferences(project);

        Assert.Equal(expectedProjects, directProjects);
        Assert.Empty(project.Descendants("Reference"));
        Assert.Empty(project.Descendants("Import"));
        Assert.DoesNotContain(
            project.Descendants("PackageReference"),
            element =>
                ((string?)element.Attribute("Include"))
                    is not ("Microsoft.NET.Test.Sdk" or "xunit" or "xunit.runner.visualstudio")
        );
    }

    [Theory]
    [InlineData("src/ModsBase/Runtime", BaseRuntime, BaseDomain)]
    [InlineData("src/Mods/ZeroDay/Plugin", ZeroDayPlugin, BaseDomain, BaseRuntime, ZeroDayDomain)]
    public void ShippingProductDeclarationsUseAllowedProjects(
        string directory,
        string assembly,
        params string[] expectedProjects
    )
    {
        XElement project = XElement.Load(
            Path.Combine(RepositoryRoot, directory, assembly + ".csproj")
        );

        string[] directProjects = ProjectReferences(project);

        Assert.Equal(expectedProjects, directProjects);
        Assert.NotEmpty(project.Descendants("Reference"));
        Assert.All(
            project.Descendants("Reference"),
            reference =>
            {
                Assert.Equal("false", (string?)reference.Attribute("Private"));
                Assert.StartsWith("$(ShippingRefsDir)/", (string?)reference.Attribute("HintPath"));
            }
        );
    }

    private static string[] ProjectReferences(XElement project) =>
        project
            .Descendants("ProjectReference")
            .Select(element =>
                Path.GetFileNameWithoutExtension((string?)element.Attribute("Include"))!
            )
            .Order(StringComparer.Ordinal)
            .ToArray();

    internal static string Output(string name) =>
        Path.Combine(AppContext.BaseDirectory, name + ".dll");

    private static string[] DisallowedReferences(
        AssemblyDefinition assembly,
        HashSet<string> allowed
    ) =>
        assembly
            .MainModule.AssemblyReferences.Select(reference => reference.Name)
            .Where(name => !allowed.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string FindRoot()
    {
        for (
            DirectoryInfo? location = new(AppContext.BaseDirectory);
            location != null;
            location = location.Parent
        )
        {
            if (File.Exists(Path.Combine(location.FullName, "DojinshiShopMods.sln")))
            {
                return location.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            "Could not locate DojinshiShopMods.sln from the test output."
        );
    }
}
