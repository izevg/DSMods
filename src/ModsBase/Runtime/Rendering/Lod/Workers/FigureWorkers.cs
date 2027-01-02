using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

internal enum FigureJobStep
{
    Prepare = 0,
    Decode = 1,
}

internal enum FigureNotice
{
    RequestReadback = 0,
    InputValidated = 1,
    MeshReady = 2,
    Complete = 3,
    Failed = 4,
}

internal sealed record FigureJob(
    int Generation,
    int Ticket,
    FigureJobStep Step,
    IReadOnlyList<FigureLodKind> Kinds,
    IReadOnlyList<FigureChannel> Channels,
    IReadOnlyList<FigureRange> Slots,
    int VertexCount,
    bool Wide,
    System.Numerics.Vector3 Min,
    System.Numerics.Vector3 Max,
    ReadOnlyMemory<byte> Layout,
    byte[]? ImmutableSource,
    IReadOnlyList<byte[]>? Streams,
    string Description,
    ReadbackLease? ReadbackLease = null
);

internal sealed record FigureResult(
    int Generation,
    int Ticket,
    FigureNotice Notice,
    FigureLodKind Kind = FigureLodKind.None,
    FigureGeometry? Geometry = null,
    string? Message = null
);

internal sealed class FigureWorkers : IDisposable
{
    private readonly ReadbackMarkerTracker _marker;
    private readonly FigureDiskCache _cache;
    private readonly BlockingCollection<FigureJob> _jobs = new(FigureLodPolicy.QueueLimit);
    private readonly ConcurrentQueue<FigureResult> _results = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly object _lifetime = new();
    private int _remaining = 2;
    private bool _disposed;

    internal FigureWorkers(ReadbackMarkerTracker marker, string threadName = "ModsBase mesh LOD")
    {
        _marker = marker;
        _cache = marker.Cache;
        for (int i = 0; i < _remaining; i++)
        {
            new Thread(Work)
            {
                IsBackground = true,
                Name = threadName,
                Priority = ThreadPriority.BelowNormal,
            }.Start();
        }
    }

    internal bool TrySubmit(FigureJob job) => _jobs.TryAdd(job);

    internal bool TryReceive(out FigureResult? result) => _results.TryDequeue(out result);

    internal void Cancel()
    {
        lock (_lifetime)
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            if (_remaining == 0)
            {
                _disposed = true;
                _jobs.Dispose();
                _stop.Dispose();
            }
            else
            {
                _stop.Cancel();
            }
        }
    }

    private void Work()
    {
        try
        {
            foreach (FigureJob job in _jobs.GetConsumingEnumerable(_stop.Token))
            {
                RunJob(job);
            }
        }
        catch (OperationCanceledException)
        {
            // The queue and active geometry operations share the scene lifetime.
        }
        finally
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                lock (_lifetime)
                {
                    Dispose();
                }
            }
        }
    }

    private void RunJob(FigureJob job)
    {
        try
        {
            if (job.Step == FigureJobStep.Prepare)
            {
                Prepare(job);
            }
            else
            {
                Decode(job);
            }
        }
        catch (Exception error)
            when (error
                    is IOException
                        or UnauthorizedAccessException
                        or CryptographicException
                        or ArgumentException
                        or OverflowException
            )
        {
            Report(job, FigureNotice.Failed, message: error.Message);
        }
    }

    private void Prepare(FigureJob job)
    {
        if (_marker.PreviousCrashDetected)
        {
            Report(job, FigureNotice.Failed, message: "A previous GPU readback did not finish.");
            return;
        }

        byte[]? immutable = NonEmpty(job.ImmutableSource);
        var missing = new List<FigureLodKind>();
        foreach (FigureLodKind kind in job.Kinds)
        {
            FigureGeometry? geometry = immutable is not null
                ? _cache.FromIndex(immutable, kind)
                : null;
            if (geometry is null)
            {
                missing.Add(kind);
            }
            else
            {
                Report(job, FigureNotice.MeshReady, kind, geometry);
            }
        }

        if (missing.Count == 0)
        {
            Report(job, FigureNotice.Complete);
            return;
        }

        Report(job, FigureNotice.RequestReadback);
    }

    private void Decode(FigureJob job)
    {
        byte[][]? streams = job.Streams is null ? null : AsArray(job.Streams);
        FigureGeometry? source = streams is null
            ? null
            : FigureStreams.Decode(
                streams,
                AsArray(job.Channels),
                AsArray(job.Slots),
                job.VertexCount,
                job.Wide,
                job.Min,
                job.Max,
                _stop.Token
            );
        if (source is null || streams is null)
        {
            Report(job, FigureNotice.Failed, message: "GPU readback geometry failed validation.");
            return;
        }

        job.ReadbackLease?.Release();

        Report(job, FigureNotice.InputValidated);
        SimplifyKinds(job, source, streams);
        Report(job, FigureNotice.Complete);
    }

    private void SimplifyKinds(FigureJob job, FigureGeometry source, byte[][] streams)
    {
        var sections = new byte[streams.Length + 1][];
        Array.Copy(streams, sections, streams.Length);
        sections[streams.Length] = job.Layout.ToArray();
        byte[]? immutable = NonEmpty(job.ImmutableSource);
        foreach (FigureLodKind kind in job.Kinds)
        {
            _stop.Token.ThrowIfCancellationRequested();
            byte[] key = FigureCacheFormat.GeometryKey(sections, kind);
            FigureGeometry? mesh = _cache.Read(key, kind);
            if (mesh is null)
            {
                mesh = FigureSimplifier.Reduce(source, kind, _stop.Token);
                if (mesh is not null)
                {
                    _cache.Write(mesh, kind, key, immutable);
                }
            }

            if (mesh is not null)
            {
                Report(job, FigureNotice.MeshReady, kind, mesh);
            }
        }
    }

    private static byte[]? NonEmpty(byte[]? value) => value is { Length: > 0 } ? value : null;

    private static T[] AsArray<T>(IReadOnlyList<T> items)
    {
        if (items is T[] array)
        {
            return array;
        }

        var copy = new T[items.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = items[i];
        }

        return copy;
    }

    private void Report(
        FigureJob job,
        FigureNotice notice,
        FigureLodKind kind = FigureLodKind.None,
        FigureGeometry? geometry = null,
        string? message = null
    )
    {
        if (!_stop.IsCancellationRequested)
        {
            _results.Enqueue(new(job.Generation, job.Ticket, notice, kind, geometry, message));
        }
    }
}
