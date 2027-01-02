using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Vec3 = System.Numerics.Vector3;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

internal interface IMeshReadbackSession
{
    int Ticket { get; }
    bool Submitted { get; }
    IReadOnlyList<byte[]>? Data { get; }
    bool Failed { get; }
    long ElapsedMs { get; }
    bool Request(Mesh mesh, Func<bool>? beforeSubmit = null);
    void Cancel(Action? released);
}

public sealed class AsyncMeshLodRuntime : IAsyncMeshLodRuntime
{
    private const int MaxTrackedTickets = 32;

    private sealed class TrackedTicket(
        long externalTicket,
        int internalTicket,
        Mesh source,
        FigureMeshLayout layout,
        FigureJob job,
        IMeshLodSink sink
    )
    {
        internal long ExternalTicket { get; } = externalTicket;
        internal int InternalTicket { get; } = internalTicket;
        internal Mesh Source { get; } = source;
        internal FigureMeshLayout Layout { get; } = layout;
        internal FigureJob Job { get; } = job;
        internal IMeshLodSink Sink { get; } = sink;
        internal bool Complete { get; set; }
        internal bool Cancelled { get; set; }
        internal bool Revoked { get; set; }
        internal int PublishedCount { get; set; }
        internal int AcceptedCount { get; set; }
        internal int LastCheckedFrame { get; set; } = -1;
        internal ReadbackLease? ReadbackLease { get; set; }

        internal bool Usable(int frame, Func<FigureMeshLayout, Mesh, bool> matches)
        {
            if (Cancelled)
            {
                return false;
            }

            if (LastCheckedFrame != frame && !Revoked)
            {
                LastCheckedFrame = frame;
                Revoked = !matches(Layout, Source);
            }

            return !Revoked;
        }
    }

    private readonly ReadbackMarkerTracker _marker;
    private readonly Action<string>? _logInfo;
    private readonly Action<string>? _logWarning;
    private readonly Func<bool> _supportsReadback;
    private readonly Func<Mesh, FigureMeshLayout?> _readLayout;
    private readonly Func<FigureMeshLayout, Mesh, bool> _matchesLayout;
    private readonly Func<int, FigureMeshLayout, IMeshReadbackSession> _createReadback;
    private readonly Func<FigureGeometry, FigureLodKind, Bounds, Mesh> _buildMesh;
    private readonly Action<Mesh> _destroyMesh;
    private readonly Func<long> _getTimestamp;

    private readonly Dictionary<long, TrackedTicket> _byExternal = [];
    private readonly Dictionary<int, TrackedTicket> _byInternal = [];
    private FigureWorkers? _workers;
    private IMeshReadbackSession? _readback;
    private FigureResult? _delayed;
    private int _generation;
    private int _nextInternalTicket;
    private long _nextExternalTicket;
    private int _activeInputTicket;
    private int _lastMeshUploadFrame = -1;
    private int _readbackStartedFrame;
    private long _readbackStartedTimestamp;
    private int _liveReadbackCount;
    private bool _failed;
    private bool _disposed;

    public AsyncMeshLodRuntime(
        string cacheDirectory,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null
    )
        : this(
            cacheDirectory,
            logInfo,
            logWarning,
            supportsReadback: DefaultSupportsReadback,
            readLayout: FigureMeshLayout.Read,
            matchesLayout: static (layout, mesh) => layout.Matches(mesh),
            createReadback: static (ticket, layout) => new FigureReadback(ticket, layout),
            buildMesh: static (geo, kind, bounds) =>
                FigureUnityMesh.Build(geo, kind, bounds, namePrefix: "ModsBase"),
            destroyMesh: static mesh => Object.Destroy(mesh),
            getTimestamp: Stopwatch.GetTimestamp
        ) { }

    internal AsyncMeshLodRuntime(
        string cacheDirectory,
        Action<string>? logInfo,
        Action<string>? logWarning,
        Func<bool> supportsReadback,
        Func<Mesh, FigureMeshLayout?> readLayout,
        Func<FigureMeshLayout, Mesh, bool> matchesLayout,
        Func<int, FigureMeshLayout, IMeshReadbackSession> createReadback,
        Func<FigureGeometry, FigureLodKind, Bounds, Mesh> buildMesh,
        Action<Mesh> destroyMesh,
        Func<long> getTimestamp
    )
    {
        if (string.IsNullOrWhiteSpace(cacheDirectory))
        {
            throw new ArgumentException(
                "Cache directory must be non-empty.",
                nameof(cacheDirectory)
            );
        }

        _marker = new ReadbackMarkerTracker(cacheDirectory);
        _logInfo = logInfo;
        _logWarning = logWarning;
        _supportsReadback = supportsReadback;
        _readLayout = readLayout;
        _matchesLayout = matchesLayout;
        _createReadback = createReadback;
        _buildMesh = buildMesh;
        _destroyMesh = destroyMesh;
        _getTimestamp = getTimestamp;
    }

    public bool HasActiveReadback =>
        _activeInputTicket != 0
        || _readback is not null
        || Volatile.Read(ref _liveReadbackCount) > 0;

    public PortResult<long> TrySubmit(MeshLodRequest request)
    {
        if (_disposed)
        {
            return new(PortStatus.WrongPhase, 0);
        }

        if (_failed || !_supportsReadback())
        {
            return new(PortStatus.Unavailable, 0);
        }

        if (request is null || request.Source == null || request.Sink is null)
        {
            return new(PortStatus.Invalid, 0);
        }

        FigureLodKind[] kinds = BuildKinds(request.ShadowProxy, request.VisualLod1);
        if (kinds.Length == 0)
        {
            return new(PortStatus.Invalid, 0);
        }

        if (
            _activeInputTicket != 0
            || _byExternal.Count >= MaxTrackedTickets
            || PendingCount() >= FigureLodPolicy.QueueLimit
        )
        {
            return new(PortStatus.Busy, 0);
        }

        FigureMeshLayout? layout = _readLayout(request.Source);
        if (layout is null)
        {
            return new(PortStatus.Invalid, 0);
        }

        return EnqueueRequest(request, kinds, layout);
    }

    private PortResult<long> EnqueueRequest(
        MeshLodRequest request,
        FigureLodKind[] kinds,
        FigureMeshLayout layout
    )
    {
        _workers ??= new FigureWorkers(_marker);
        int internalTicket = ++_nextInternalTicket;
        long externalTicket = ++_nextExternalTicket;
        byte[]? immutable = BuildImmutableKey(request.ImmutableSource, layout);
        var job = new FigureJob(
            _generation,
            internalTicket,
            FigureJobStep.Prepare,
            kinds,
            layout.Channels,
            layout.Slots,
            layout.VertexCount,
            layout.Wide,
            ToVec3(layout.Bounds.min),
            ToVec3(layout.Bounds.max),
            layout.Signature,
            immutable,
            null,
            request.Description ?? string.Empty
        );
        if (!_workers.TrySubmit(job))
        {
            return new(PortStatus.Busy, 0);
        }

        var tracked = new TrackedTicket(
            externalTicket,
            internalTicket,
            request.Source,
            layout,
            job,
            request.Sink
        );
        _byExternal.Add(externalTicket, tracked);
        _byInternal.Add(internalTicket, tracked);
        _activeInputTicket = internalTicket;
        return new(PortStatus.Ready, externalTicket);
    }

    public void Pump(int frame)
    {
        if (_disposed || _failed || _workers is null || !PumpReadback())
        {
            return;
        }

        if (_delayed is { } delayed)
        {
            if (_lastMeshUploadFrame == frame)
            {
                return;
            }

            _delayed = null;
            Accept(delayed, frame);
            if (_failed || _disposed)
            {
                return;
            }
        }

        while (
            _workers is not null
            && _workers.TryReceive(out FigureResult? result)
            && result is not null
        )
        {
            if (result.Notice == FigureNotice.MeshReady && _lastMeshUploadFrame == frame)
            {
                _delayed = result;
                return;
            }

            Accept(result, frame);
            if (_failed || _disposed)
            {
                return;
            }
        }
    }

    public void Cancel(long ticket)
    {
        if (!_byExternal.Remove(ticket, out TrackedTicket? tracked))
        {
            return;
        }

        tracked.Cancelled = true;
        _byInternal.Remove(tracked.InternalTicket);
        if (_activeInputTicket == tracked.InternalTicket)
        {
            _activeInputTicket = 0;
        }

        if (_readback is not null && _readback.Ticket == tracked.InternalTicket)
        {
            ReadbackLease? lease = tracked.ReadbackLease;
            tracked.ReadbackLease = null;
            _readback.Cancel(lease is not null ? lease.ReleaseAsync : null);
            _readback = null;
        }
        else if (tracked.ReadbackLease is { } pendingLease)
        {
            tracked.ReadbackLease = null;
            pendingLease.ReleaseAsync();
        }
    }

    public void Reset() => ResetCore(preserveProbe: false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ResetCore(preserveProbe: false);
    }

    private bool PumpReadback()
    {
        if (_readback is not { } readback)
        {
            return true;
        }

        if (readback.Failed)
        {
            Fail($"GPU readback failed after {readback.ElapsedMs} ms.", preserveProbe: true);
            return false;
        }

        if (
            readback.Data is { } streams
            && _byInternal.TryGetValue(readback.Ticket, out TrackedTicket? tracked)
            && _workers?.TrySubmit(
                tracked.Job with
                {
                    Step = FigureJobStep.Decode,
                    Streams = streams,
                    ReadbackLease = tracked.ReadbackLease,
                }
            ) == true
        )
        {
            _readback = null;
        }

        return true;
    }

    private void Accept(FigureResult result, int frame)
    {
        if (
            result.Generation != _generation
            || !_byInternal.TryGetValue(result.Ticket, out TrackedTicket? tracked)
            || tracked.Cancelled
        )
        {
            return;
        }

        if (result.Notice == FigureNotice.Failed)
        {
            Fail(result.Message ?? "Unknown mesh LOD failure.", preserveProbe: true);
            return;
        }

        switch (result.Notice)
        {
            case FigureNotice.RequestReadback:
                StartReadback(tracked, frame);
                break;
            case FigureNotice.InputValidated:
                HandleInputValidated(tracked, frame);
                break;
            case FigureNotice.MeshReady:
                PublishMesh(result, tracked, frame);
                break;
            case FigureNotice.Complete:
                FinishTicket(tracked, frame, PortStatus.Ready);
                break;
        }
    }

    private void StartReadback(TrackedTicket tracked, int frame)
    {
        if (
            tracked.Source == null
            || !tracked.Usable(frame, _matchesLayout)
            || !tracked.Sink.IsCurrent(tracked.ExternalTicket, tracked.Source)
        )
        {
            EvictTicket(tracked, notifyStatus: PortStatus.Stale);
            return;
        }

        _readbackStartedFrame = frame;
        _readbackStartedTimestamp = _getTimestamp();
        _logInfo?.Invoke(
            $"Probing {tracked.Job.Description}, {string.Join("/", tracked.Layout.LogicalBytes)} bytes."
        );
        _readback = _createReadback(tracked.InternalTicket, tracked.Layout);
        ReadbackLease? lease = null;
        if (
            !_readback.Request(
                tracked.Source,
                () => TryBeginTrackedReadback(tracked.Job.Description, out lease)
            )
        )
        {
            bool submitted = _readback.Submitted;
            if (!submitted)
            {
                lease?.Release();
                _readback = null;
            }
            else
            {
                tracked.ReadbackLease = lease;
            }

            Fail("A vertex or index buffer could not be read.", preserveProbe: submitted);
            return;
        }

        tracked.ReadbackLease = lease;
    }

    private bool TryBeginTrackedReadback(string description, out ReadbackLease? lease)
    {
        Interlocked.Increment(ref _liveReadbackCount);
        lease = _marker.TryBegin(description, () => Interlocked.Decrement(ref _liveReadbackCount));
        if (lease is null)
        {
            Interlocked.Decrement(ref _liveReadbackCount);
            return false;
        }

        return true;
    }

    private void HandleInputValidated(TrackedTicket tracked, int frame)
    {
        if (_activeInputTicket == tracked.InternalTicket)
        {
            _activeInputTicket = 0;
        }

        long elapsedMs = (_getTimestamp() - _readbackStartedTimestamp) * 1000 / Stopwatch.Frequency;
        _logInfo?.Invoke(
            $"GPU readback PASS in {frame - _readbackStartedFrame} frames, {elapsedMs} ms."
        );
        tracked.Sink.OnReadbackValidated(tracked.ExternalTicket);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Sink rejection or exception must destroy the newly built Unity mesh without leaking."
    )]
    private void PublishMesh(FigureResult result, TrackedTicket tracked, int frame)
    {
        FigureGeometry? geometry = result.Geometry;
        if (
            geometry is null
            || tracked.Source == null
            || !tracked.Usable(frame, _matchesLayout)
            || !tracked.Sink.IsCurrent(tracked.ExternalTicket, tracked.Source)
        )
        {
            tracked.Revoked = true;
            return;
        }

        _lastMeshUploadFrame = frame;
        tracked.PublishedCount++;
        Mesh mesh = _buildMesh(geometry, result.Kind, tracked.Layout.Bounds);
        bool accepted = false;
        try
        {
            accepted = tracked.Sink.TryAccept(tracked.ExternalTicket, result.Kind, mesh);
            if (accepted)
            {
                tracked.AcceptedCount++;
            }
        }
        catch (Exception error)
        {
            _logWarning?.Invoke($"Mesh LOD sink threw on accept: {error.Message}");
        }
        finally
        {
            if (!accepted)
            {
                _destroyMesh(mesh);
            }
        }
    }

    private void FinishTicket(TrackedTicket tracked, int frame, PortStatus status)
    {
        tracked.Complete = true;
        bool stale =
            tracked.Revoked
            || tracked.Source == null
            || !tracked.Usable(frame, _matchesLayout)
            || !tracked.Sink.IsCurrent(tracked.ExternalTicket, tracked.Source)
            || (tracked.PublishedCount > 0 && tracked.AcceptedCount == 0);
        EvictTicket(tracked, notifyStatus: stale ? PortStatus.Stale : status);
    }

    private void EvictTicket(TrackedTicket tracked, PortStatus notifyStatus)
    {
        if (_activeInputTicket == tracked.InternalTicket)
        {
            _activeInputTicket = 0;
        }

        bool removed = _byExternal.Remove(tracked.ExternalTicket);
        _byInternal.Remove(tracked.InternalTicket);
        if (removed && !tracked.Cancelled && !_disposed)
        {
            tracked.Sink.Completed(tracked.ExternalTicket, notifyStatus);
        }
    }

    private void Fail(string detail, bool preserveProbe)
    {
        var pending = new List<TrackedTicket>(_byExternal.Values);
        ResetCore(preserveProbe);
        _failed = true;
        _logWarning?.Invoke($"Figure GPU readback FAIL. {detail}");
        foreach (TrackedTicket tracked in pending)
        {
            if (!tracked.Cancelled && !_disposed)
            {
                tracked.Sink.Completed(tracked.ExternalTicket, PortStatus.Faulted);
            }
        }
    }

    private void ResetCore(bool preserveProbe)
    {
        _generation++;
        int readbackTicket = _readback?.Ticket ?? 0;
        ReadbackLease? activeLease = null;
        if (
            readbackTicket != 0
            && _byInternal.TryGetValue(readbackTicket, out TrackedTicket? activeTicket)
        )
        {
            activeLease = activeTicket.ReadbackLease;
            activeTicket.ReadbackLease = null;
        }

        if (preserveProbe)
        {
            activeLease?.PreserveMarker();
        }

        _readback?.Cancel(activeLease is not null ? activeLease.ReleaseAsync : null);
        foreach (TrackedTicket ticket in _byExternal.Values)
        {
            if (ticket.ReadbackLease is { } pendingLease)
            {
                ticket.ReadbackLease = null;
                if (preserveProbe)
                {
                    pendingLease.PreserveMarker();
                }

                pendingLease.ReleaseAsync();
            }
        }

        _workers?.Cancel();
        _readback = null;
        _workers = null;
        _delayed = null;
        _byExternal.Clear();
        _byInternal.Clear();
        _activeInputTicket = 0;
        _lastMeshUploadFrame = -1;
        if (!preserveProbe)
        {
            _failed = false;
        }
    }

    private int PendingCount()
    {
        int count = 0;
        foreach (TrackedTicket ticket in _byExternal.Values)
        {
            if (!ticket.Complete && !ticket.Cancelled)
            {
                count++;
            }
        }

        return count;
    }

    private static bool DefaultSupportsReadback() =>
        SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12
        && SystemInfo.supportsAsyncGPUReadback;

    private static FigureLodKind[] BuildKinds(bool proxy, bool visual)
    {
        if (proxy && visual)
        {
            return [FigureLodKind.ShadowProxy, FigureLodKind.VisualLod1];
        }

        if (proxy)
        {
            return [FigureLodKind.ShadowProxy];
        }

        return visual ? [FigureLodKind.VisualLod1] : Array.Empty<FigureLodKind>();
    }

    private static byte[]? BuildImmutableKey(MeshSourceIdentity? identity, FigureMeshLayout layout)
    {
        if (
            identity is null
            || string.IsNullOrWhiteSpace(identity.Build)
            || string.IsNullOrWhiteSpace(identity.AssetId)
            || string.IsNullOrWhiteSpace(identity.Node)
        )
        {
            return null;
        }

        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8);
        writer.Write(identity.Build);
        writer.Write(identity.AssetId);
        writer.Write(identity.Variant);
        writer.Write(identity.Node);
        byte[] signature = layout.Signature.ToArray();
        writer.Write(signature.Length);
        writer.Write(signature);
        return data.ToArray();
    }

    private static Vec3 ToVec3(Vector3 point) => new(point.x, point.y, point.z);
}
