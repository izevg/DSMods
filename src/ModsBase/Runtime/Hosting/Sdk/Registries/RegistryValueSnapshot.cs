using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Sdk;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

internal static class RegistryValueSnapshot
{
    private const BindingFlags InstanceFieldFlags =
        BindingFlags.Instance
        | BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

    private static readonly ConcurrentDictionary<Type, bool> s_deepImmutableTypes = new();
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> s_instanceFields = new();
    private static readonly Type s_cultureAwareComparerType =
        StringComparer.CurrentCulture.GetType();

    private sealed class ObjectReferenceComparer : IEqualityComparer<object>
    {
        internal static ObjectReferenceComparer Instance { get; } = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class VisitKeyComparer : IEqualityComparer<(object Instance, bool WrapReadOnly)>
    {
        internal static VisitKeyComparer Instance { get; } = new();

        public bool Equals(
            (object Instance, bool WrapReadOnly) x,
            (object Instance, bool WrapReadOnly) y
        ) => ReferenceEquals(x.Instance, y.Instance) && x.WrapReadOnly == y.WrapReadOnly;

        public int GetHashCode((object Instance, bool WrapReadOnly) obj) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Instance), obj.WrapReadOnly);
    }

    internal static bool IsSupported<TEntry>(TEntry value)
    {
        if (value is null)
        {
            return true;
        }

        var seen = new HashSet<object>(ObjectReferenceComparer.Instance);
        return IsSupportedGraph(value, seen);
    }

    internal static TEntry Copy<TEntry>(TEntry value, bool wrapReadOnly)
    {
        if (value is null || IsDeeplyImmutableType(typeof(TEntry)))
        {
            return value;
        }

        var visited = new Dictionary<(object Instance, bool WrapReadOnly), object>(
            VisitKeyComparer.Instance
        );
        return (TEntry)CopyObject(value, typeof(TEntry), wrapReadOnly, visited)!;
    }

    internal static bool RequiresCopyOnRead<TEntry>(Dictionary<NamespacedId, TEntry> entries)
    {
        if (IsDeeplyImmutableType(typeof(TEntry)))
        {
            return false;
        }

        var seen = new HashSet<object>(ObjectReferenceComparer.Instance);
        foreach (TEntry entry in entries.Values)
        {
            if (entry is not null && ContainsMutableState(entry, seen))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDeeplyImmutableType(Type type)
    {
        if (s_deepImmutableTypes.TryGetValue(type, out bool cached))
        {
            return cached;
        }

        var visiting = new HashSet<Type>();
        bool result = ComputeDeeplyImmutableType(type, visiting, out bool hitCycle);
        if (!hitCycle)
        {
            s_deepImmutableTypes.TryAdd(type, result);
        }

        return result;
    }

    private static bool ComputeDeeplyImmutableType(
        Type type,
        HashSet<Type> visiting,
        out bool hitCycle
    )
    {
        hitCycle = false;
        if (s_deepImmutableTypes.TryGetValue(type, out bool cached))
        {
            return cached;
        }

        if (IsScalarImmutable(type))
        {
            return true;
        }

        if ((!type.IsValueType && !type.IsSealed) || type.IsArray || IsUnsupportedType(type))
        {
            return false;
        }

        if (type.IsGenericType && IsKnownCollectionDefinition(type.GetGenericTypeDefinition()))
        {
            return false;
        }

        if (!visiting.Add(type))
        {
            hitCycle = true;
            return false;
        }

        try
        {
            return AreAllFieldsDeeplyImmutable(type, visiting, out hitCycle);
        }
        finally
        {
            visiting.Remove(type);
        }
    }

    private static bool AreAllFieldsDeeplyImmutable(
        Type type,
        HashSet<Type> visiting,
        out bool hitCycle
    )
    {
        hitCycle = false;
        FieldInfo[] fields = GetInstanceFields(type);
        bool anyCycle = false;
        for (int i = 0; i < fields.Length; i++)
        {
            FieldInfo field = fields[i];
            if (!field.IsInitOnly)
            {
                return false;
            }

            if (!ComputeDeeplyImmutableType(field.FieldType, visiting, out bool childCycle))
            {
                anyCycle |= childCycle;
                if (!childCycle)
                {
                    return false;
                }
            }
        }

        if (anyCycle)
        {
            hitCycle = true;
            return false;
        }

        return true;
    }

    private static bool IsSupportedGraph(object value, HashSet<object> seen)
    {
        Type type = value.GetType();
        if (IsScalarImmutable(type))
        {
            return true;
        }

        if (IsUnsupportedType(type))
        {
            return false;
        }

        if (!type.IsValueType && !seen.Add(value))
        {
            return true;
        }

        if (value is Array array)
        {
            return IsSupportedArray(array, seen);
        }

        if (type.IsGenericType && IsKnownCollectionDefinition(type.GetGenericTypeDefinition()))
        {
            return IsSupportedCollection(value, type, seen);
        }

        FieldInfo[] fields = GetInstanceFields(type);
        for (int i = 0; i < fields.Length; i++)
        {
            object? fieldValue = fields[i].GetValue(value);
            if (fieldValue is not null && !IsSupportedGraph(fieldValue, seen))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSupportedArray(Array array, HashSet<object> seen)
    {
        if (array.Rank != 1 || array.GetLowerBound(0) != 0)
        {
            return false;
        }

        for (int i = 0; i < array.Length; i++)
        {
            object? item = array.GetValue(i);
            if (item is not null && !IsSupportedGraph(item, seen))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSupportedCollection(object value, Type type, HashSet<object> seen)
    {
        Type def = type.GetGenericTypeDefinition();
        Type[] args = type.GetGenericArguments();
        if (def == typeof(Dictionary<,>))
        {
            object? comparer = type.GetProperty("Comparer")?.GetValue(value);
            if (!IsSupportedEqualityComparer(comparer, args[0]))
            {
                return false;
            }

            return AreDictionaryEntriesSupported((IDictionary)value, seen);
        }

        if (def == typeof(SortedDictionary<,>))
        {
            object? comparer = type.GetProperty("Comparer")?.GetValue(value);
            if (!IsSupportedOrderingComparer(comparer, args[0]))
            {
                return false;
            }

            return AreDictionaryEntriesSupported((IDictionary)value, seen);
        }

        if (def == typeof(HashSet<>))
        {
            object? comparer = type.GetProperty("Comparer")?.GetValue(value);
            if (!IsSupportedEqualityComparer(comparer, args[0]))
            {
                return false;
            }

            return AreSequenceItemsSupported((IEnumerable)value, seen);
        }

        if (def == typeof(ReadOnlyDictionary<,>))
        {
            return IsSupportedReadOnlyDictionary(value, type, seen);
        }

        return AreSequenceItemsSupported((IEnumerable)value, seen);
    }

    private static bool IsSupportedReadOnlyDictionary(object value, Type type, HashSet<object> seen)
    {
        object? inner = ExtractInnerDictionary(value, type);
        if (inner is null)
        {
            return false;
        }

        Type innerType = inner.GetType();
        if (!innerType.IsGenericType)
        {
            return false;
        }

        Type innerDef = innerType.GetGenericTypeDefinition();
        if (innerDef != typeof(Dictionary<,>) && innerDef != typeof(SortedDictionary<,>))
        {
            return false;
        }

        return IsSupportedCollection(inner, innerType, seen);
    }

    private static bool AreDictionaryEntriesSupported(IDictionary dictionary, HashSet<object> seen)
    {
        foreach (DictionaryEntry entry in dictionary)
        {
            if (
                !IsSupportedGraph(entry.Key, seen)
                || (entry.Value is not null && !IsSupportedGraph(entry.Value, seen))
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreSequenceItemsSupported(IEnumerable sequence, HashSet<object> seen)
    {
        foreach (object? item in sequence)
        {
            if (item is not null && !IsSupportedGraph(item, seen))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSupportedEqualityComparer(object? comparer, Type keyType)
    {
        if (comparer is null || IsKnownImmutableStringComparer(comparer))
        {
            return true;
        }

        object defaultComparer = typeof(EqualityComparer<>)
            .MakeGenericType(keyType)
            .GetProperty("Default")!
            .GetValue(null)!;
        return ReferenceEquals(comparer, defaultComparer);
    }

    private static bool IsSupportedOrderingComparer(object? comparer, Type keyType)
    {
        if (comparer is null || IsKnownImmutableStringComparer(comparer))
        {
            return true;
        }

        object defaultComparer = typeof(Comparer<>)
            .MakeGenericType(keyType)
            .GetProperty("Default")!
            .GetValue(null)!;
        return ReferenceEquals(comparer, defaultComparer);
    }

    private static bool IsKnownImmutableStringComparer(object comparer)
    {
        if (
            ReferenceEquals(comparer, StringComparer.Ordinal)
            || ReferenceEquals(comparer, StringComparer.OrdinalIgnoreCase)
            || ReferenceEquals(comparer, StringComparer.InvariantCulture)
            || ReferenceEquals(comparer, StringComparer.InvariantCultureIgnoreCase)
        )
        {
            return true;
        }

        Type type = comparer.GetType();
        if (type != s_cultureAwareComparerType || type.Assembly != typeof(string).Assembly)
        {
            return false;
        }

        return StringComparer.CurrentCulture.Equals(comparer)
            || StringComparer.CurrentCultureIgnoreCase.Equals(comparer)
            || StringComparer.InvariantCulture.Equals(comparer)
            || StringComparer.InvariantCultureIgnoreCase.Equals(comparer);
    }

    private static bool ContainsMutableState(object value, HashSet<object> seen)
    {
        Type type = value.GetType();
        if (IsScalarImmutable(type) || IsDeeplyImmutableType(type))
        {
            return false;
        }

        if (type.IsArray || value is ICloneable)
        {
            return true;
        }

        if (!type.IsValueType && !seen.Add(value))
        {
            return false;
        }

        if (type.IsGenericType)
        {
            Type def = type.GetGenericTypeDefinition();
            if (
                def == typeof(List<>)
                || def == typeof(Dictionary<,>)
                || def == typeof(SortedDictionary<,>)
                || def == typeof(HashSet<>)
            )
            {
                return true;
            }

            if (def == typeof(ReadOnlyCollection<>) || def == typeof(ReadOnlyDictionary<,>))
            {
                return AnyEnumerableElementMutable((IEnumerable)value, seen);
            }
        }

        FieldInfo[] fields = GetInstanceFields(type);
        for (int i = 0; i < fields.Length; i++)
        {
            if (!fields[i].IsInitOnly)
            {
                return true;
            }

            object? fieldValue = fields[i].GetValue(value);
            if (fieldValue is not null && ContainsMutableState(fieldValue, seen))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyEnumerableElementMutable(IEnumerable sequence, HashSet<object> seen)
    {
        foreach (object? item in sequence)
        {
            if (item is not null && ContainsMutableState(item, seen))
            {
                return true;
            }
        }

        return false;
    }

    private static object? CopyObject(
        object? value,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        if (value is null)
        {
            return null;
        }

        Type runtimeType = value.GetType();
        if (IsScalarImmutable(runtimeType) || IsDeeplyImmutableType(runtimeType))
        {
            return value;
        }

        if (
            !runtimeType.IsValueType
            && visited.TryGetValue((value, wrapReadOnly), out object? existing)
            && targetType.IsInstanceOfType(existing)
        )
        {
            return existing;
        }

        if (value is Array array)
        {
            return CopyArray(array, targetType, wrapReadOnly, visited);
        }

        if (runtimeType.IsGenericType)
        {
            object? copiedCollection = TryCopyGenericCollection(
                value,
                runtimeType,
                targetType,
                wrapReadOnly,
                visited
            );
            if (copiedCollection is not null)
            {
                return copiedCollection;
            }
        }

        return CopyFields(value, runtimeType, wrapReadOnly, visited);
    }

    private static object CopyArray(
        Array array,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type elementType = array.GetType().GetElementType()!;
        var cloned = (Array)array.Clone();
        object result = cloned;
        bool wrapped = false;
        if (wrapReadOnly)
        {
            Type readOnlyType = typeof(ReadOnlyCollection<>).MakeGenericType(elementType);
            if (targetType.IsAssignableFrom(readOnlyType))
            {
                result = Activator.CreateInstance(readOnlyType, cloned)!;
                wrapped = true;
            }
        }

        visited[(array, wrapped)] = result;
        if (!IsDeeplyImmutableType(elementType))
        {
            for (int i = 0; i < cloned.Length; i++)
            {
                object? item = cloned.GetValue(i);
                cloned.SetValue(CopyObject(item, elementType, wrapReadOnly: false, visited), i);
            }
        }

        return result;
    }

    private static object? TryCopyGenericCollection(
        object value,
        Type runtimeType,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type definition = runtimeType.GetGenericTypeDefinition();
        if (definition == typeof(List<>))
        {
            return CopyList(value, runtimeType, targetType, wrapReadOnly, visited);
        }

        if (definition == typeof(Dictionary<,>))
        {
            return CopyDictionary(value, runtimeType, targetType, wrapReadOnly, visited);
        }

        if (definition == typeof(SortedDictionary<,>))
        {
            return CopySortedDictionary(value, runtimeType, targetType, wrapReadOnly, visited);
        }

        if (definition == typeof(HashSet<>))
        {
            return CopyHashSet(value, runtimeType, wrapReadOnly, visited);
        }

        if (definition == typeof(ReadOnlyCollection<>))
        {
            return CopyReadOnlyCollection(value, runtimeType, wrapReadOnly, visited);
        }

        if (definition == typeof(ReadOnlyDictionary<,>))
        {
            return CopyReadOnlyDictionary(value, runtimeType, wrapReadOnly, visited);
        }

        return null;
    }

    private static object CopyList(
        object value,
        Type runtimeType,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type elementType = runtimeType.GetGenericArguments()[0];
        var source = (IList)value;
        if (wrapReadOnly)
        {
            Type readOnlyType = typeof(ReadOnlyCollection<>).MakeGenericType(elementType);
            if (targetType.IsAssignableFrom(readOnlyType))
            {
                Array backing = Array.CreateInstance(elementType, source.Count);
                object wrapped = Activator.CreateInstance(readOnlyType, backing)!;
                visited[(value, true)] = wrapped;
                for (int i = 0; i < source.Count; i++)
                {
                    backing.SetValue(
                        CopyObject(source[i], elementType, wrapReadOnly: true, visited),
                        i
                    );
                }

                return wrapped;
            }
        }

        var copy = (IList)Activator.CreateInstance(runtimeType, source.Count)!;
        visited[(value, false)] = copy;
        for (int i = 0; i < source.Count; i++)
        {
            copy.Add(CopyObject(source[i], elementType, wrapReadOnly: false, visited));
        }

        return copy;
    }

    private static object CopyDictionary(
        object value,
        Type runtimeType,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type[] args = runtimeType.GetGenericArguments();
        var source = (IDictionary)value;
        object? comparer = runtimeType.GetProperty("Comparer")?.GetValue(value);
        var copy = (IDictionary)Activator.CreateInstance(runtimeType, [source.Count, comparer])!;
        return PopulateDictionaryCopy(value, copy, args, targetType, wrapReadOnly, visited);
    }

    private static object CopySortedDictionary(
        object value,
        Type runtimeType,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type[] args = runtimeType.GetGenericArguments();
        object? comparer = runtimeType.GetProperty("Comparer")?.GetValue(value);
        var copy = (IDictionary)Activator.CreateInstance(runtimeType, [comparer])!;
        return PopulateDictionaryCopy(value, copy, args, targetType, wrapReadOnly, visited);
    }

    private static object PopulateDictionaryCopy(
        object value,
        IDictionary copy,
        Type[] args,
        Type targetType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        object result = copy;
        bool wrapped = false;
        if (wrapReadOnly)
        {
            Type readOnlyType = typeof(ReadOnlyDictionary<,>).MakeGenericType(args);
            if (targetType.IsAssignableFrom(readOnlyType))
            {
                result = Activator.CreateInstance(readOnlyType, copy)!;
                wrapped = true;
            }
        }

        visited[(value, wrapped)] = result;
        foreach (DictionaryEntry entry in (IDictionary)value)
        {
            object copiedKey = CopyObject(entry.Key, args[0], wrapReadOnly: false, visited)!;
            object? copiedVal = CopyObject(entry.Value, args[1], wrapReadOnly, visited);
            copy.Add(copiedKey, copiedVal);
        }

        return result;
    }

    private static object CopyHashSet(
        object value,
        Type runtimeType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type elementType = runtimeType.GetGenericArguments()[0];
        object? comparer = runtimeType.GetProperty("Comparer")?.GetValue(value);
        object copy = Activator.CreateInstance(runtimeType, [comparer])!;
        visited[(value, wrapReadOnly)] = copy;
        MethodInfo add = runtimeType.GetMethod("Add", [elementType])!;
        foreach (object? item in (IEnumerable)value)
        {
            add.Invoke(copy, [CopyObject(item, elementType, wrapReadOnly: false, visited)]);
        }

        return copy;
    }

    private static object CopyReadOnlyCollection(
        object value,
        Type runtimeType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type elementType = runtimeType.GetGenericArguments()[0];
        var source = (IList)value;
        Array backing = Array.CreateInstance(elementType, source.Count);
        object copy = Activator.CreateInstance(runtimeType, backing)!;
        visited[(value, wrapReadOnly)] = copy;
        for (int i = 0; i < source.Count; i++)
        {
            backing.SetValue(CopyObject(source[i], elementType, wrapReadOnly: true, visited), i);
        }

        return copy;
    }

    private static object CopyReadOnlyDictionary(
        object value,
        Type runtimeType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        Type[] args = runtimeType.GetGenericArguments();
        object inner = ExtractInnerDictionary(value, runtimeType)!;
        Type innerType = inner.GetType();
        object? comparer = innerType.GetProperty("Comparer")?.GetValue(inner);
        IDictionary copy =
            innerType.GetGenericTypeDefinition() == typeof(SortedDictionary<,>)
                ? (IDictionary)Activator.CreateInstance(innerType, [comparer])!
                : (IDictionary)
                    Activator.CreateInstance(innerType, [((IDictionary)value).Count, comparer])!;
        object wrapped = Activator.CreateInstance(runtimeType, copy)!;
        visited[(value, wrapReadOnly)] = wrapped;
        foreach (DictionaryEntry entry in (IDictionary)value)
        {
            object copiedKey = CopyObject(entry.Key, args[0], wrapReadOnly: false, visited)!;
            object? copiedVal = CopyObject(entry.Value, args[1], wrapReadOnly: true, visited);
            copy.Add(copiedKey, copiedVal);
        }

        return wrapped;
    }

    private static object? ExtractInnerDictionary(object value, Type runtimeType)
    {
        FieldInfo? field =
            runtimeType.GetField("m_dictionary", InstanceFieldFlags)
            ?? runtimeType.GetField("_dictionary", InstanceFieldFlags);
        return field?.GetValue(value);
    }

    private static object CopyFields(
        object value,
        Type runtimeType,
        bool wrapReadOnly,
        Dictionary<(object Instance, bool WrapReadOnly), object> visited
    )
    {
        object copy = RuntimeHelpers.GetUninitializedObject(runtimeType);
        if (!runtimeType.IsValueType)
        {
            visited[(value, wrapReadOnly)] = copy;
        }

        FieldInfo[] fields = GetInstanceFields(runtimeType);
        for (int i = 0; i < fields.Length; i++)
        {
            FieldInfo field = fields[i];
            object? fieldValue = field.GetValue(value);
            object? copied = CopyObject(fieldValue, field.FieldType, wrapReadOnly: false, visited);
            field.SetValue(copy, copied);
        }

        return copy;
    }

    private static FieldInfo[] GetInstanceFields(Type type) =>
        s_instanceFields.GetOrAdd(type, CollectInstanceFields);

    private static FieldInfo[] CollectInstanceFields(Type type)
    {
        var fields = new List<FieldInfo>();
        for (
            Type? current = type;
            current is not null && current != typeof(object);
            current = current.BaseType
        )
        {
            fields.AddRange(current.GetFields(InstanceFieldFlags));
        }

        return fields.ToArray();
    }

    private static bool IsScalarImmutable(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(Guid)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan)
        || type == typeof(Version)
        || type == typeof(Uri);

    private static bool IsUnsupportedType(Type type) =>
        typeof(Delegate).IsAssignableFrom(type)
        || typeof(MemberInfo).IsAssignableFrom(type)
        || typeof(Stream).IsAssignableFrom(type)
        || typeof(WaitHandle).IsAssignableFrom(type)
        || typeof(UnityEngine.Object).IsAssignableFrom(type)
        || type == typeof(IntPtr)
        || type == typeof(UIntPtr);

    private static bool IsKnownCollectionDefinition(Type definition) =>
        definition == typeof(List<>)
        || definition == typeof(Dictionary<,>)
        || definition == typeof(SortedDictionary<,>)
        || definition == typeof(HashSet<>)
        || definition == typeof(ReadOnlyCollection<>)
        || definition == typeof(ReadOnlyDictionary<,>);
}
