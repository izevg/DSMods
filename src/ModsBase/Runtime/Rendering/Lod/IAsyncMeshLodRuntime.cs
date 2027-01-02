using System;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

public interface IAsyncMeshLodRuntime : IDisposable
{
    bool HasActiveReadback { get; }

    PortResult<long> TrySubmit(MeshLodRequest request);

    void Pump(int frame);

    void Cancel(long ticket);
}

public interface IMeshLodSink
{
    bool IsCurrent(long ticket, Mesh source);

    void OnReadbackValidated(long ticket);

    bool TryAccept(long ticket, FigureLodKind kind, Mesh result);

    void Completed(long ticket, PortStatus status);
}
