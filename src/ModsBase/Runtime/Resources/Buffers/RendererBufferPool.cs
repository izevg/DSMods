using System;
using System.Collections.Generic;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Buffers;

public static class RendererBufferPool
{
    [ThreadStatic]
    private static ListBufferPool<Renderer>? s_pool;

    public static BufferLease<Renderer> Rent() => new(s_pool ??= new ListBufferPool<Renderer>());

    // Synchronous hot paths pair these calls with a finally block and avoid allocating a handle.
    internal static List<Renderer> RentList() => (s_pool ??= new ListBufferPool<Renderer>()).Rent();

    internal static void ReturnList(List<Renderer> list) => s_pool!.Return(list);
}
