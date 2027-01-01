using System;
using System.Reflection;
using MonoMod.Utils;

namespace DojinshiShop.ModsBase.TestKit.Harmony;

internal static class PatchedMethodCompiler
{
    internal static TDelegate Compile<TDelegate>(
        MethodInfo original,
        Action<DynamicMethodDefinition> transform
    )
        where TDelegate : Delegate
    {
        using var definition = new DynamicMethodDefinition(original);
        transform(definition);
        return definition.Generate().CreateDelegate<TDelegate>();
    }
}
