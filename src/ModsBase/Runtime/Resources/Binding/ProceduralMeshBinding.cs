using System;
using System.Diagnostics.CodeAnalysis;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Ownership;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DojinshiShop.ModsBase.Runtime.Resources.Binding;

public sealed class ProceduralMeshBinding : IDisposable
{
    private readonly IResourceRetirement<Object> _retirement;
    private readonly Func<MeshGeometryData, IResourceRetirement<Object>, Mesh> _stage;
    private TeardownScope? _installed;
    private bool _closed;

    public ProceduralMeshBinding(IResourceRetirement<Object> retirement)
        : this(retirement, Upload) { }

    internal ProceduralMeshBinding(
        IResourceRetirement<Object> retirement,
        Func<MeshGeometryData, IResourceRetirement<Object>, Mesh> stage
    )
    {
        _retirement = retirement;
        _stage = stage;
    }

    public void Swap(MeshGeometryData geometry, MeshBindingTarget target) =>
        Swap(geometry, target.Apply);

    internal void BindShared(Mesh mesh, MeshBindingTarget target, Action? releaseMesh) =>
        Swap(
            () =>
                _installed is null
                    ? mesh
                    : throw new InvalidOperationException(
                        "A shared mesh requires a fresh binding."
                    ),
            target.Apply,
            releaseMesh
        );

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "Swap registers the owner's disposal before staging the mesh."
    )]
    internal void Swap(MeshGeometryData geometry, Func<Mesh, TeardownScope, Action> apply)
    {
        var owner = new RenderResourceOwner(_retirement);
        Swap(() => owner.Own(_stage(geometry, _retirement)), apply, owner.Dispose);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Staged Unity resources must roll back after any binding error."
    )]
    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "Rollback owns staged bindings until commit discards the unused undo journal."
    )]
    private void Swap(
        Func<Mesh> stage,
        Func<Mesh, TeardownScope, Action> apply,
        Action? releaseMesh
    )
    {
        var rollback = new TeardownScope();
        if (releaseMesh is not null)
        {
            rollback.Register(releaseMesh);
        }
        Action release;
        try
        {
            if (_closed)
            {
                throw new ObjectDisposedException(nameof(ProceduralMeshBinding));
            }

            release = apply(stage(), rollback);
        }
        catch (Exception error)
        {
            Rollback(error, rollback);
            throw;
        }

        Commit(releaseMesh, release);
    }

    [SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The binding retains the cleanup lease until replacement or disposal."
    )]
    private void Commit(Action? releaseMesh, Action release)
    {
        TeardownScope? previous = _installed;
        var installed = new TeardownScope();
        if (releaseMesh is not null)
        {
            installed.Register(releaseMesh);
        }
        installed.Register(release);
        _installed = installed;
        previous?.Dispose();
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Partial binding and failed cleanup propagate together."
    )]
    private static void Rollback(Exception error, TeardownScope bindings)
    {
        try
        {
            bindings.Dispose();
        }
        catch (Exception cleanup)
        {
            throw new AggregateException(error, cleanup);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "Bindings must be cleared before retirement and failures are observable."
    )]
    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _installed?.Dispose();
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Retire the staged mesh even if a native upload fails."
    )]
    internal static Mesh Upload(MeshGeometryData data, IResourceRetirement<Object> retirement)
    {
        var mesh = new Mesh();
        try
        {
            UploadGeometry(data, mesh);
            return mesh;
        }
        catch (Exception error)
        {
            try
            {
                retirement.Retire(mesh);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(error, cleanup);
            }

            throw;
        }
    }

    private static void UploadGeometry(MeshGeometryData data, Mesh mesh)
    {
        mesh.hideFlags = HideFlags.DontSave;
        mesh.indexFormat =
            data.Positions.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = Array.ConvertAll(data.Positions.ToArray(), ToUnity);
        mesh.normals = Array.ConvertAll(data.Normals.ToArray(), ToUnity);
        mesh.uv = Array.ConvertAll(data.Uvs.ToArray(), static v => new Vector2(v.X, v.Y));
        mesh.subMeshCount = 2;
        mesh.SetTriangles(data.ClothTriangles.ToArray(), 0, calculateBounds: false);
        mesh.SetTriangles(data.TrimTriangles.ToArray(), 1, calculateBounds: false);
        mesh.RecalculateTangents();
        var (min, max) = data.Bounds;
        Vector3 size = ToUnity(max - min);
        mesh.bounds = new Bounds(ToUnity(min) + size / 2f, size);
    }

    private static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
