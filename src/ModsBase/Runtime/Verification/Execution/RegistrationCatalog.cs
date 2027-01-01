using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using DojinshiShop.ModsBase.Runtime.Patching;
using HarmonyLib;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal static class RegistrationCatalog
{
    internal static VerificationCatalog Capture(
        string guid,
        IEnumerable<string> moduleIds,
        IEnumerable<string> activeModuleIds,
        int failedModules
    )
    {
        var owners = moduleIds
            .Select(id => PatchInstaller.GetOwner(guid, id))
            .ToHashSet(StringComparer.Ordinal);
        var rows = Harmony
            .GetAllPatchedMethods()
            .SelectMany(original =>
                PatchInspector
                    .Read(original)
                    .Where(patch => owners.Contains(patch.Owner))
                    .Select(patch => (Original: Signature(original), Patch: patch))
            )
            .ToArray();
        var lines = rows.Select(row => Row(row.Original, row.Patch))
            .OrderBy(line => line, StringComparer.Ordinal);
        return new(
            activeModuleIds.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            rows.Select(row => row.Original)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray(),
            rows.Select(row => (row.Original, row.Patch.Owner)).Distinct().Count(),
            rows.Length,
            ProbeProfile.Digest(Encoding.ASCII.GetBytes(string.Join("\n", lines))),
            failedModules
        );
    }

    private static string Row(string original, PatchInspector.PatchIdentity patch) =>
        FormattableString.Invariant(
            $"{original}|{patch.Owner}|{patch.Kind}|{Signature(patch.Method)}|{(patch.Priority == Priority.Normal ? -1 : patch.Priority)}|{patch.Before}|{patch.After}"
        );

    internal static string Signature(MethodBase method) =>
        FormattableString.Invariant(
            $"{TypeName(method.DeclaringType!)}::{method.Name}`{(method.IsGenericMethod ? method.GetGenericArguments().Length : 0)}({string.Join(",", method.GetParameters().Select(ParameterName))})->{(method is MethodInfo info ? TypeName(info.ReturnType) : "void")}"
        );

    private static string ParameterName(ParameterInfo parameter) =>
        (
            parameter.IsOut ? "out "
            : parameter.IsIn ? "in "
            : ""
        ) + TypeName(parameter.ParameterType);

    private static string TypeName(Type type)
    {
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is null ? "!" : "!!")
                + type.GenericParameterPosition.ToString(CultureInfo.InvariantCulture);
        if (type.IsByRef)
            return TypeName(type.GetElementType()!) + "&";
        if (type.IsPointer)
            return TypeName(type.GetElementType()!) + "*";
        if (type.IsArray)
            return TypeName(type.GetElementType()!)
                + "["
                + new string(',', type.GetArrayRank() - 1)
                + "]";
        string assembly =
            type.Assembly == typeof(object).Assembly
                ? "System.Private.CoreLib"
                : type.Assembly.GetName().Name!;
        string name =
            assembly
            + ":"
            + (type.IsGenericType ? type.GetGenericTypeDefinition().FullName : type.FullName);
        return type.IsGenericType
            ? name + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">"
            : name;
    }
}
