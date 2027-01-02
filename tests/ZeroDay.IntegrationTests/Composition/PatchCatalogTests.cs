using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DojinshiShop.ModsBase.Runtime.Patching;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class PatchCatalogTests
{
    [Fact]
    public void AllSevenModulePlansMatchTheFrozenRegistrationBaseline()
    {
        var modules = ZeroDayModules.Create();

        var entries = modules
            .SelectMany(module =>
                module
                    .CreatePatchPlan()
                    .Capture()
                    .SelectMany(target =>
                        target.Methods.Select(patch =>
                            (
                                Owner: PatchInstaller.GetOwner(ZeroDayPlugin.Guid, module.Id),
                                target.Original,
                                patch.Kind,
                                Callback: patch.Method.method,
                                patch.Method.priority,
                                Before: string.Join(",", patch.Method.before ?? []),
                                After: string.Join(",", patch.Method.after ?? [])
                            )
                        )
                    )
            )
            .ToArray();
        string[] lines = entries
            .Select(entry =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Signature(entry.Original)}|{entry.Owner}|{entry.Kind}|{Signature(entry.Callback)}|{entry.priority}|{entry.Before}|{entry.After}"
                )
            )
            .Order(StringComparer.Ordinal)
            .ToArray();
        string digest = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)))
        );

        using var catalog = typeof(PatchCatalogTests).Assembly.GetManifestResourceStream(
            "FrozenPatchCatalog.txt"
        );
        Assert.NotNull(catalog);
        using var reader = new StreamReader(catalog);
        Assert.Equal(reader.ReadToEnd(), string.Join('\n', lines));
        Assert.Equal(
            entries.Length,
            entries.Select(entry => (entry.Owner, entry.Original, entry.Kind)).Distinct().Count()
        );
        Assert.Equal(7, modules.Count);
        Assert.Equal("5648A5F0DA7D23301C225ED4825E687F36E1D424B5CBE1A7F89A34B0CF1C7C53", digest);
        Assert.Equal(133, entries.Select(entry => entry.Original).Distinct().Count());
        Assert.Equal(
            143,
            entries.Select(entry => (entry.Owner, entry.Original)).Distinct().Count()
        );
        Assert.Equal(196, entries.Length);
    }

    private static string Signature(MethodBase method) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{TypeName(method.DeclaringType!)}::{method.Name}`{(method.IsGenericMethod ? method.GetGenericArguments().Length : 0)}({string.Join(",", method.GetParameters().Select(ParameterName))})->{(method is MethodInfo info ? TypeName(info.ReturnType) : "void")}"
        );

    private static string ParameterName(ParameterInfo parameter) =>
        (
            parameter.IsOut ? "out "
            : parameter.IsIn ? "in "
            : string.Empty
        ) + TypeName(parameter.ParameterType);

    private static string TypeName(Type type)
    {
        if (type.IsByRef)
            return TypeName(type.GetElementType()!) + "&";
        if (type.IsArray)
            return TypeName(type.GetElementType()!)
                + "["
                + new string(',', type.GetArrayRank() - 1)
                + "]";
        string name =
            type.Assembly.GetName().Name
            + ":"
            + (type.IsGenericType ? type.GetGenericTypeDefinition().FullName : type.FullName);
        return type.IsGenericType
            ? name + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">"
            : name;
    }
}
