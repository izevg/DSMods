using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DojinshiShop.ModsBase.TestKit.Unity;

internal static class FakeUnityObject
{
    [StructLayout(LayoutKind.Sequential)]
    private sealed class UnityObjectLayout
    {
        public IntPtr CachedPtr;
    }

    internal static T CreateLive<T>()
        where T : UnityEngine.Object => (T)CreateLive(typeof(T));

    internal static UnityEngine.Object CreateLive(Type type)
    {
        var instance = (UnityEngine.Object)RuntimeHelpers.GetUninitializedObject(type);
        SetCachedPtr(instance, new IntPtr(1));
        return instance;
    }

    internal static T CreateDestroyed<T>()
        where T : UnityEngine.Object
    {
        var instance = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        SetCachedPtr(instance, IntPtr.Zero);
        return instance;
    }

    internal static void MarkDestroyed(UnityEngine.Object instance) =>
        SetCachedPtr(instance, IntPtr.Zero);

    internal static void SetField(object target, string fieldName, object? value)
    {
        FieldInfo field =
            target
                .GetType()
                .GetField(
                    fieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                )
            ?? throw new MissingFieldException(target.GetType().FullName, fieldName);
        field.SetValue(target, value);
    }

    internal static void SetStaticProperty(Type type, string propertyName, object? value)
    {
        PropertyInfo prop =
            type.GetProperty(
                propertyName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            ) ?? throw new MissingMemberException(type.FullName, propertyName);
        prop.SetValue(null, value);
    }

    private static void SetCachedPtr(UnityEngine.Object instance, IntPtr value)
    {
        Unsafe.As<UnityObjectLayout>(instance).CachedPtr = value;
    }
}
