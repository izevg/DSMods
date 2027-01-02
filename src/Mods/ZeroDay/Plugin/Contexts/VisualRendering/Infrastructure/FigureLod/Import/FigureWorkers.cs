using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

namespace DojinshiShop.ZeroDay.Contexts.VisualRendering;

internal enum FigureJobStep
{
    Prepare,
    Decode,
}

internal enum FigureNotice
{
    RequestReadback,
    InputValidated,
    MeshReady,
    Complete,
    Failed,
    CustomProviderVerified,
}

internal sealed record FigureJob(
    int Generation,
    int Ticket,
    FigureJobStep Step,
    FigureLodKind[] Kinds,
    FigureChannel[] Channels,
    FigureRange[] Slots,
    int VertexCount,
    bool Wide,
    System.Numerics.Vector3 Min,
    System.Numerics.Vector3 Max,
    byte[] Layout,
    byte[]? ImmutableSource,
    byte[][]? Streams,
    string Description,
    string? CustomProvider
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
    private const string CustomItemsHash =
        "36A443F439435DF060AF20403EEDB4ADE8DA192FF28F2F7BD67424F90FF5FF49";
    private readonly FigureDiskCache _cache;
    private readonly BlockingCollection<FigureJob> _jobs = new(FigureLodPolicy.QueueLimit);
    private readonly ConcurrentQueue<FigureResult> _results = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly object _lifetime = new();
    private readonly string _markerOwner = Guid.NewGuid().ToString("N");
    private bool _clearMarkerOnStop;
    private int _remaining = 2;
    private bool _disposed;

    internal FigureWorkers(string directory)
    {
        _cache = new(directory);
        for (int i = 0; i < _remaining; i++)
        {
            new Thread(Work)
            {
                IsBackground = true,
                Name = "ZeroDay figure LOD",
                Priority = ThreadPriority.BelowNormal,
            }.Start();
        }
    }

    internal bool TrySubmit(FigureJob job) => _jobs.TryAdd(job);

    internal bool TryReceive(out FigureResult? result) => _results.TryDequeue(out result);

    internal void ReleaseProbeAfterCallbacks() =>
        ThreadPool.QueueUserWorkItem(_ => _cache.ClearMarker(_markerOwner));

    internal bool TryMarkReadback(string description)
    {
        try
        {
            _cache.Mark(_markerOwner, description);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal bool ClearReadbackMarker() => _cache.ClearMarker(_markerOwner);

    internal void Cancel(bool clearMarkerOnStop)
    {
        lock (_lifetime)
        {
            _clearMarkerOnStop = clearMarkerOnStop;
            Dispose();
        }
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
                return;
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
                    if (_clearMarkerOnStop)
                    {
                        _cache.ClearMarker(_markerOwner);
                    }

                    Dispose();
                }
            }
        }
    }

    private void Prepare(FigureJob job)
    {
        if (job.CustomProvider is { } provider)
        {
            using var stream = File.OpenRead(provider);
            using var sha = SHA256.Create();
            string hash = BitConverter
                .ToString(sha.ComputeHash(stream))
                .Replace("-", "", StringComparison.Ordinal);
            if (string.Equals(hash, CustomItemsHash, StringComparison.Ordinal))
            {
                Report(job, FigureNotice.CustomProviderVerified);
            }

            return;
        }

        if (File.Exists(_cache.Marker))
        {
            Report(job, FigureNotice.Failed, message: "A previous GPU readback did not finish.");
            return;
        }

        var missing = new System.Collections.Generic.List<FigureLodKind>();
        foreach (FigureLodKind kind in job.Kinds)
        {
            FigureGeometry? geometry = job.ImmutableSource is { } stable
                ? _cache.FromIndex(stable, kind)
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
        byte[][]? streams = job.Streams;
        FigureGeometry? source = streams is null
            ? null
            : FigureStreams.Decode(
                streams,
                job.Channels,
                job.Slots,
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

        if (!_cache.ClearMarker(_markerOwner))
        {
            Report(job, FigureNotice.Failed, message: "Could not clear the GPU readback marker.");
            return;
        }

        Report(job, FigureNotice.InputValidated);
        var sections = new byte[streams.Length + 1][];
        Array.Copy(streams, sections, streams.Length);
        sections[streams.Length] = job.Layout;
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
                    _cache.Write(mesh, kind, key, job.ImmutableSource);
                }
            }

            if (mesh is not null)
            {
                Report(job, FigureNotice.MeshReady, kind, mesh);
            }
        }

        Report(job, FigureNotice.Complete);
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
