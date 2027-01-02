using System;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Hosting;
using DojinshiShop.ModsBase.Domain.Sdk.Leases;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Leases;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class CounterClaim
{
    private static readonly NamespacedId CounterProperty = new("modsbase", "counter-geometry");
    private static readonly NamespacedId SharedMeshProperty = new("modsbase", "shared-mesh");
    private static readonly NamespacedId WidenerOwner = new("com.dojinshishop.zeroday", "widener");

    private static IModContext? s_context;
    private static IResourceSlots? s_slots;

    internal sealed class ClaimLease(ILease geometryLease, ILease meshLease) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                meshLease.Dispose();
            }
            finally
            {
                geometryLease.Dispose();
            }
        }
    }

    internal static void Connect(IModContext context)
    {
        if (!context.Services.TryGet(out IResourceSlots? slots) || slots is null)
        {
            throw new InvalidOperationException(
                "CounterGoodsLayout requires trusted IResourceSlots from ModsBase."
            );
        }

        s_context = context;
        s_slots = slots;
        context.OnTeardown(() =>
        {
            if (ReferenceEquals(s_context, context))
            {
                s_context = null;
                s_slots = null;
            }
        });
    }

    internal static bool TryAcquire(Transform unit, MeshFilter filter, out ClaimLease? claim)
    {
        IModContext? context = s_context;
        IResourceSlots? slots = s_slots;
        if (context is null || slots is null)
        {
            claim = null;
            return true;
        }

        Handle unitHandle = slots.Identify(unit, CounterProperty);
        PortResult<ILease?> geometry = context
            .Leases.For(SdkLeaseKeys.CounterGeometry)
            .TryAcquire(unitHandle, WidenerOwner);
        if (!geometry.IsReady || geometry.Value is null)
        {
            claim = null;
            return false;
        }

        Handle filterHandle = slots.Identify(filter, SharedMeshProperty);
        PortResult<ILease?> mesh = context
            .Leases.For(SdkLeaseKeys.SharedMesh)
            .TryAcquire(filterHandle, WidenerOwner);
        if (!mesh.IsReady || mesh.Value is null)
        {
            geometry.Value.Dispose();
            claim = null;
            return false;
        }

        claim = new ClaimLease(geometry.Value, mesh.Value);
        return true;
    }
}
