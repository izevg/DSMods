using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Buffers;

public static class ComponentBufferPool<T>
    where T : Component
{
    [ThreadStatic]
    private static ListBufferPool<T>? s_pool;

    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Each Unity component type has its own bounded thread-local scratch lists."
    )]
    public static BufferLease<T> Rent() => new(s_pool ??= new ListBufferPool<T>());
}
