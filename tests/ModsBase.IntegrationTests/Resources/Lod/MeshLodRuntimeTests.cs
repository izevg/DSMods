using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Runtime.Rendering.Lod;
using DojinshiShop.ModsBase.TestKit.Fixtures;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;
using NumVec2 = System.Numerics.Vector2;
using NumVec3 = System.Numerics.Vector3;
using NumVec4 = System.Numerics.Vector4;

namespace DojinshiShop.ModsBase.IntegrationTests.Resources.Lod;

public sealed class MeshLodRuntimeTests
{
    private sealed class RecordingSink : IMeshLodSink
    {
        internal bool Current { get; set; } = true;
        internal bool AcceptMesh { get; set; } = true;
        internal bool ThrowOnAccept { get; set; }
        internal int ValidatedCount { get; private set; }
        internal List<(long Ticket, FigureLodKind Kind, Mesh Mesh)> Accepted { get; } = [];
        internal List<(long Ticket, PortStatus Status)> CompletedStatuses { get; } = [];

        public bool IsCurrent(long ticket, Mesh source) => Current;

        public void OnReadbackValidated(long ticket) => ValidatedCount++;

        public bool TryAccept(long ticket, FigureLodKind kind, Mesh result)
        {
            if (ThrowOnAccept)
            {
                throw new InvalidOperationException("sink accept failure");
            }

            if (!AcceptMesh)
            {
                return false;
            }

            Accepted.Add((ticket, kind, result));
            return true;
        }

        public void Completed(long ticket, PortStatus status) =>
            CompletedStatuses.Add((ticket, status));
    }

    private sealed class FakeReadback(
        int ticket,
        bool failBeforeSubmit,
        bool failAfterSubmit,
        bool deferCancelRelease = false
    ) : IMeshReadbackSession
    {
        internal bool Cancelled { get; private set; }
        internal Action? PendingRelease { get; private set; }
        public int Ticket { get; } = ticket;
        public bool Submitted { get; private set; }
        public IReadOnlyList<byte[]>? Data { get; set; }
        public bool Failed { get; set; }
        public long ElapsedMs => 5;

        public bool Request(Mesh mesh, Func<bool>? beforeSubmit = null)
        {
            if (failBeforeSubmit)
            {
                return false;
            }

            if (beforeSubmit is not null && !beforeSubmit())
            {
                return false;
            }

            Submitted = true;
            return !failAfterSubmit;
        }

        public void Cancel(Action? released)
        {
            Cancelled = true;
            if (deferCancelRelease)
            {
                PendingRelease = released;
            }
            else
            {
                released?.Invoke();
            }
        }
    }

    [Fact]
    public void CacheHitDeliversOneMeshPerFrameAcrossTwoCamerasAndDestroysRejectedMeshes()
    {
        using var cacheDir = new TemporaryDirectory();
        var identity = new MeshSourceIdentity("build-1", "fig-a", 0, "Model");
        FigureMeshLayout layout = FakeLayout();
        SeedCache(cacheDir.Path, identity, layout, FigureLodKind.ShadowProxy);
        SeedCache(cacheDir.Path, identity, layout, FigureLodKind.VisualLod1);

        int destroyed = 0;
        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            logInfo: null,
            logWarning: null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: static (t, _) => new FakeReadback(t, false, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: _ => destroyed++,
            getTimestamp: Stopwatch.GetTimestamp
        );
        var sink = new RecordingSink();
        var source = FakeUnityObject.CreateLive<Mesh>();

        PortResult<long> submit = runtime.TrySubmit(
            new MeshLodRequest(source, true, true, identity, "cached fig", sink)
        );
        Assert.True(submit.IsReady);
        Assert.Equal(1L, submit.Value);
        Assert.Empty(sink.Accepted);

        // Wait for worker to enqueue both cached meshes, then pump twice on the same frame.
        PumpUntil(runtime, frame: 10, () => sink.Accepted.Count == 1);
        runtime.Pump(frame: 10);
        Assert.Single(sink.Accepted);

        // Next frame delivers the second cached mesh and completes.
        PumpUntil(runtime, frame: 11, () => sink.CompletedStatuses.Count == 1);
        Assert.Equal(2, sink.Accepted.Count);
        Assert.Equal(PortStatus.Ready, sink.CompletedStatuses[0].Status);
        Assert.Equal(0, destroyed);
    }

    [Fact]
    public void UnavailableDeviceStaleOwnerAndSinkRejectionAreHandledCleanly()
    {
        using var cacheDir = new TemporaryDirectory();
        using var unavailable = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => false,
            readLayout: static _ => FakeLayout(),
            matchesLayout: static (_, _) => true,
            createReadback: static (t, _) => new FakeReadback(t, false, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );
        var sink = new RecordingSink();
        PortResult<long> result = unavailable.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                null,
                "unavail",
                sink
            )
        );
        Assert.Equal(PortStatus.Unavailable, result.Status);

        int destroyed = 0;
        var identity = new MeshSourceIdentity("build-2", "fig-b", 0, "Model");
        FigureMeshLayout layout = FakeLayout();
        SeedCache(cacheDir.Path, identity, layout, FigureLodKind.ShadowProxy);
        using var rejecting = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: static (t, _) => new FakeReadback(t, false, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: _ => destroyed++,
            getTimestamp: Stopwatch.GetTimestamp
        );
        var rejectSink = new RecordingSink { ThrowOnAccept = true };
        PortResult<long> submitted = rejecting.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                identity,
                "reject",
                rejectSink
            )
        );
        Assert.True(submitted.IsReady);
        PumpUntil(rejecting, frame: 20, () => rejectSink.CompletedStatuses.Count == 1);
        Assert.Equal(1, destroyed);
    }

    [Fact]
    public void ReadbackFailureBeforeSubmitClearsMarkerWhileCancelSuppressesLateCallbacks()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        FigureMeshLayout layout = FakeLayout();

        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: static (t, _) => new FakeReadback(t, failBeforeSubmit: true, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );
        var sink = new RecordingSink();
        PortResult<long> submitted = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                null,
                "fail before submit",
                sink
            )
        );
        Assert.True(submitted.IsReady);
        PumpUntil(runtime, frame: 30, () => sink.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Faulted, sink.CompletedStatuses[0].Status);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void NullImmutableSourceSkipsIndexCacheSoDistinctCustomFiguresNeverShareLods()
    {
        using var cacheDir = new TemporaryDirectory();
        (FigureMeshLayout layout, byte[][] cubeA) = BuildClosedCubeStreams(offsetX: 0f);
        (_, byte[][] cubeB) = BuildClosedCubeStreams(offsetX: 0.4f);

        int readbackCount = 0;
        var builtGeometries = new List<FigureGeometry>();
        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
            {
                readbackCount++;
                return new FakeReadback(ticket, false, false)
                {
                    Data = readbackCount == 1 ? cubeA : cubeB,
                };
            },
            buildMesh: (geo, _, _) =>
            {
                builtGeometries.Add(geo);
                return FakeUnityObject.CreateLive<Mesh>();
            },
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

        var sinkA = new RecordingSink();
        PortResult<long> subA = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: true,
                VisualLod1: false,
                ImmutableSource: null,
                Description: "custom-a",
                Sink: sinkA
            )
        );
        Assert.True(subA.IsReady);
        PumpUntil(runtime, frame: 40, () => sinkA.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Ready, sinkA.CompletedStatuses[0].Status);
        Assert.Equal(1, readbackCount);
        Assert.Empty(Directory.GetFiles(cacheDir.Path, "*.idx"));

        var sinkB = new RecordingSink();
        PortResult<long> subB = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: true,
                VisualLod1: false,
                ImmutableSource: null,
                Description: "custom-b",
                Sink: sinkB
            )
        );
        Assert.True(subB.IsReady);
        PumpUntil(runtime, frame: 41, () => sinkB.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Ready, sinkB.CompletedStatuses[0].Status);
        Assert.Equal(2, readbackCount);
        Assert.Equal(2, builtGeometries.Count);
        Assert.Empty(Directory.GetFiles(cacheDir.Path, "*.idx"));

        float avgXA = AverageX(builtGeometries[0]);
        float avgXB = AverageX(builtGeometries[1]);
        Assert.True(MathF.Abs(avgXB - avgXA) > 0.25f);
    }

    [Fact]
    public void RetryAfterCancelBeforeLateCallbackSucceedsAndClearsMarker()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        (FigureMeshLayout layout, byte[][] cubeStreams) = BuildClosedCubeStreams(offsetX: 0f);
        var readbacks = new List<FakeReadback>();

        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
            {
                var session = new FakeReadback(
                    ticket,
                    failBeforeSubmit: false,
                    failAfterSubmit: false,
                    deferCancelRelease: readbacks.Count == 0
                );
                if (readbacks.Count > 0)
                {
                    session.Data = cubeStreams;
                }

                readbacks.Add(session);
                return session;
            },
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

        var sink1 = new RecordingSink();
        PortResult<long> ticket1 = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: true,
                VisualLod1: false,
                ImmutableSource: null,
                Description: "first-attempt",
                Sink: sink1
            )
        );
        Assert.True(ticket1.IsReady);
        PumpUntil(runtime, frame: 50, () => readbacks.Count == 1);
        Assert.True(File.Exists(marker));

        runtime.Cancel(ticket1.Value);
        Assert.True(readbacks[0].Cancelled);
        Assert.NotNull(readbacks[0].PendingRelease);
        Assert.True(File.Exists(marker));

        var sink2 = new RecordingSink();
        PortResult<long> ticket2 = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: true,
                VisualLod1: false,
                ImmutableSource: null,
                Description: "retry-before-drain",
                Sink: sink2
            )
        );
        Assert.True(ticket2.IsReady);
        PumpUntil(runtime, frame: 51, () => sink2.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Ready, sink2.CompletedStatuses[0].Status);
        Assert.Equal(2, readbacks.Count);
        Assert.True(File.Exists(marker));

        readbacks[0].PendingRelease!.Invoke();
        WaitUntil(() => !File.Exists(marker));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void PreviousProcessCrashMarkerStillFaultsStartupReadback()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        File.WriteAllText(marker, "previous-process-owner\nprev");
        FigureMeshLayout layout = FakeLayout();

        using var crashedRuntime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: static (t, _) => new FakeReadback(t, false, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );
        var crashedSink = new RecordingSink();
        PortResult<long> crashedSubmit = crashedRuntime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: true,
                VisualLod1: false,
                ImmutableSource: null,
                Description: "after-crash",
                Sink: crashedSink
            )
        );
        Assert.True(crashedSubmit.IsReady);
        PumpUntil(crashedRuntime, frame: 60, () => crashedSink.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Faulted, crashedSink.CompletedStatuses[0].Status);
    }

    [Fact]
    public void DisposingRuntimeAWithDrainingCallbackDoesNotFaultReplacementRuntimeB()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        (FigureMeshLayout layout, byte[][] cubeStreams) = BuildClosedCubeStreams(offsetX: 0f);
        FakeReadback? readbackA = null;

        var runtimeA = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
                readbackA = new FakeReadback(
                    ticket,
                    failBeforeSubmit: false,
                    failAfterSubmit: false,
                    deferCancelRelease: true
                ),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

        var sinkA = new RecordingSink();
        Assert.True(
            runtimeA
                .TrySubmit(
                    new MeshLodRequest(
                        FakeUnityObject.CreateLive<Mesh>(),
                        true,
                        false,
                        null,
                        "runtime-a",
                        sinkA
                    )
                )
                .IsReady
        );
        PumpUntil(runtimeA, frame: 70, () => readbackA is not null);
        Assert.True(File.Exists(marker));

        runtimeA.Dispose();
        Assert.NotNull(readbackA!.PendingRelease);
        Assert.True(File.Exists(marker));

        using var runtimeB = CreateSimpleRuntime(cacheDir.Path, layout, cubeStreams);
        var sinkB = new RecordingSink();
        Assert.True(
            runtimeB
                .TrySubmit(
                    new MeshLodRequest(
                        FakeUnityObject.CreateLive<Mesh>(),
                        true,
                        false,
                        null,
                        "runtime-b",
                        sinkB
                    )
                )
                .IsReady
        );
        PumpUntil(runtimeB, frame: 71, () => sinkB.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Ready, sinkB.CompletedStatuses[0].Status);

        readbackA.PendingRelease!.Invoke();
        WaitUntil(() => !File.Exists(marker));
        Assert.False(File.Exists(marker));
    }

    private static AsyncMeshLodRuntime CreateSimpleRuntime(
        string directory,
        FigureMeshLayout layout,
        byte[][] streams
    ) =>
        new(
            directory,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
                new FakeReadback(ticket, false, false) { Data = streams },
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

    [Fact]
    public void LateFailedDecodeFromCancelledTicketNeverFaultsRetryTicket()
    {
        using var cacheDir = new TemporaryDirectory();
        (FigureMeshLayout layout, byte[][] validStreams) = BuildClosedCubeStreams(offsetX: 0f);
        byte[][] corruptStreams = [new byte[4], new byte[2]];
        int readbacks = 0;

        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
            {
                readbacks++;
                return new FakeReadback(ticket, false, false)
                {
                    Data = readbacks == 1 ? corruptStreams : validStreams,
                };
            },
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

        var sink1 = new RecordingSink();
        PortResult<long> t1 = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                null,
                "corrupt-cancelled",
                sink1
            )
        );
        Assert.True(t1.IsReady);
        PumpUntil(runtime, frame: 80, () => readbacks == 1);
        // Queue Decode on worker thread, then cancel before consuming the failed Decode notice.
        runtime.Pump(frame: 80);
        runtime.Cancel(t1.Value);

        var sink2 = new RecordingSink();
        PortResult<long> t2 = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                null,
                "valid-retry",
                sink2
            )
        );
        Assert.True(t2.IsReady);
        PumpUntil(runtime, frame: 81, () => sink2.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Ready, sink2.CompletedStatuses[0].Status);
        Assert.Equal(2, readbacks);
    }

    [Fact]
    public void PartialSubmissionFailurePreservesCrashMarkerWhileHasActiveReadbackDrainsToFalse()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        FigureMeshLayout layout = FakeLayout();
        FakeReadback? session = null;

        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
                session = new FakeReadback(
                    ticket,
                    failBeforeSubmit: false,
                    failAfterSubmit: true,
                    deferCancelRelease: true
                ),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );

        var sink = new RecordingSink();
        Assert.True(
            runtime
                .TrySubmit(
                    new MeshLodRequest(
                        FakeUnityObject.CreateLive<Mesh>(),
                        true,
                        false,
                        null,
                        "partial-submit",
                        sink
                    )
                )
                .IsReady
        );
        PumpUntil(runtime, frame: 90, () => sink.CompletedStatuses.Count == 1);

        Assert.Equal(PortStatus.Faulted, sink.CompletedStatuses[0].Status);
        Assert.True(File.Exists(marker));
        Assert.True(runtime.HasActiveReadback);
        Assert.NotNull(session?.PendingRelease);

        session!.PendingRelease!.Invoke();
        WaitUntil(() => !runtime.HasActiveReadback);
        Assert.False(runtime.HasActiveReadback);
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public void LayoutMutationBeforeFirstPublicationCompletesAsStale()
    {
        using var cacheDir = new TemporaryDirectory();
        var identity = new MeshSourceIdentity("build-stale", "fig-stale", 0, "Model");
        FigureMeshLayout layout = FakeLayout();
        SeedCache(cacheDir.Path, identity, layout, FigureLodKind.ShadowProxy);
        bool layoutValid = true;

        using var runtime = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: (_, _) => layoutValid,
            createReadback: static (t, _) => new FakeReadback(t, false, false),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );
        var sink = new RecordingSink();
        PortResult<long> sub = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                true,
                false,
                identity,
                "stale-before-publish",
                sink
            )
        );
        Assert.True(sub.IsReady);

        // Mutate layout before first mesh publication.
        layoutValid = false;
        PumpUntil(runtime, frame: 100, () => sink.CompletedStatuses.Count == 1);
        Assert.Empty(sink.Accepted);
        Assert.Equal(PortStatus.Stale, sink.CompletedStatuses[0].Status);
    }

    [Fact]
    public void PartialSubmissionFaultQuarantinesReplacementRuntimeImmediatelyBeforeCallbackDrains()
    {
        using var cacheDir = new TemporaryDirectory();
        string marker = Path.Combine(cacheDir.Path, "readback.inflight");
        (FigureMeshLayout layout, byte[][] cubeStreams) = BuildClosedCubeStreams(offsetX: 0f);
        FakeReadback? sessionA = null;

        var runtimeA = new AsyncMeshLodRuntime(
            cacheDir.Path,
            null,
            null,
            supportsReadback: static () => true,
            readLayout: _ => layout,
            matchesLayout: static (_, _) => true,
            createReadback: (ticket, _) =>
                sessionA = new FakeReadback(
                    ticket,
                    failBeforeSubmit: false,
                    failAfterSubmit: true,
                    deferCancelRelease: true
                ),
            buildMesh: static (_, _, _) => FakeUnityObject.CreateLive<Mesh>(),
            destroyMesh: static _ => { },
            getTimestamp: Stopwatch.GetTimestamp
        );
        var sinkA = new RecordingSink();
        Assert.True(
            runtimeA
                .TrySubmit(
                    new MeshLodRequest(
                        FakeUnityObject.CreateLive<Mesh>(),
                        true,
                        false,
                        null,
                        "partial-fault-a",
                        sinkA
                    )
                )
                .IsReady
        );
        PumpUntil(runtimeA, frame: 110, () => sinkA.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Faulted, sinkA.CompletedStatuses[0].Status);
        runtimeA.Dispose();
        Assert.NotNull(sessionA?.PendingRelease);

        // Replacement Runtime B must see immediate quarantine even BEFORE A's pending callback drains.
        using var runtimeB = CreateSimpleRuntime(cacheDir.Path, layout, cubeStreams);
        var sinkB = new RecordingSink();
        Assert.True(
            runtimeB
                .TrySubmit(
                    new MeshLodRequest(
                        FakeUnityObject.CreateLive<Mesh>(),
                        true,
                        false,
                        null,
                        "replacement-b-during-quarantine",
                        sinkB
                    )
                )
                .IsReady
        );
        PumpUntil(runtimeB, frame: 111, () => sinkB.CompletedStatuses.Count == 1);
        Assert.Equal(PortStatus.Faulted, sinkB.CompletedStatuses[0].Status);
        Assert.True(File.Exists(marker));

        sessionA!.PendingRelease!.Invoke();
        WaitUntil(() => !runtimeA.HasActiveReadback);
        Assert.False(runtimeA.HasActiveReadback);
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public void NonReducibleValidMeshCompletesAsReadyWithZeroMeshesInsteadOfStale()
    {
        using var cacheDir = new TemporaryDirectory();
        (FigureMeshLayout layout, byte[][] streams) = BuildDisjointTetrahedraStreams(count: 2500);

        using var runtime = CreateSimpleRuntime(cacheDir.Path, layout, streams);
        var sink = new RecordingSink();
        PortResult<long> submitted = runtime.TrySubmit(
            new MeshLodRequest(
                FakeUnityObject.CreateLive<Mesh>(),
                ShadowProxy: false,
                VisualLod1: true,
                ImmutableSource: null,
                Description: "non-reducible-visual",
                Sink: sink
            )
        );
        Assert.True(submitted.IsReady);
        PumpUntil(runtime, frame: 120, () => sink.CompletedStatuses.Count == 1);

        Assert.Equal(1, sink.ValidatedCount);
        Assert.Empty(sink.Accepted);
        Assert.Equal(PortStatus.Ready, sink.CompletedStatuses[0].Status);
    }

    private static (FigureMeshLayout Layout, byte[][] Streams) BuildDisjointTetrahedraStreams(
        int count
    )
    {
        var positions = new List<NumVec3>(count * 4);
        var normals = new List<NumVec3>(count * 4);
        var indices = new List<ushort>(count * 12);
        const float size = 0.01f;
        const float spacing = 0.03f;

        for (int i = 0; i < count; i++)
        {
            float ox = (i % 50) * spacing;
            float oy = ((i / 50) % 50) * spacing;
            float oz = (i / 2500) * spacing;
            ushort baseIndex = (ushort)positions.Count;
            positions.Add(new NumVec3(ox, oy, oz));
            positions.Add(new NumVec3(ox + size, oy, oz));
            positions.Add(new NumVec3(ox, oy + size, oz));
            positions.Add(new NumVec3(ox, oy, oz + size));
            normals.Add(NumVec3.UnitY);
            normals.Add(NumVec3.UnitY);
            normals.Add(NumVec3.UnitY);
            normals.Add(NumVec3.UnitY);
            indices.Add((ushort)(baseIndex + 0));
            indices.Add((ushort)(baseIndex + 2));
            indices.Add((ushort)(baseIndex + 1));
            indices.Add((ushort)(baseIndex + 0));
            indices.Add((ushort)(baseIndex + 1));
            indices.Add((ushort)(baseIndex + 3));
            indices.Add((ushort)(baseIndex + 1));
            indices.Add((ushort)(baseIndex + 2));
            indices.Add((ushort)(baseIndex + 3));
            indices.Add((ushort)(baseIndex + 2));
            indices.Add((ushort)(baseIndex + 0));
            indices.Add((ushort)(baseIndex + 3));
        }

        return EncodeCubeStreams(positions, normals, indices);
    }

    private static void WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
        {
            Thread.Sleep(10);
        }
    }

    private static float AverageX(FigureGeometry geometry)
    {
        float sum = 0f;
        for (int i = 0; i < geometry.Vertices.Length; i++)
        {
            sum += geometry.Vertices[i].Position.X;
        }

        return sum / geometry.Vertices.Length;
    }

    private static (FigureMeshLayout Layout, byte[][] Streams) BuildClosedCubeStreams(float offsetX)
    {
        const int n = 12;
        var positions = new List<NumVec3>();
        var normals = new List<NumVec3>();
        var vertexMap = new Dictionary<(int X, int Y, int Z), int>();
        var indices = new List<ushort>();

        int GetVertex(int ix, int iy, int iz)
        {
            if (!vertexMap.TryGetValue((ix, iy, iz), out int index))
            {
                index = positions.Count;
                float x = -0.5f + ((float)ix / n);
                float y = -0.5f + ((float)iy / n);
                float z = -0.5f + ((float)iz / n);
                var p = new NumVec3(x + offsetX, y, z);
                var dir = NumVec3.Normalize(new NumVec3(x, y, z));
                positions.Add(p);
                normals.Add(dir);
                vertexMap.Add((ix, iy, iz), index);
            }

            return index;
        }

        void AddFace(Func<int, int, (int X, int Y, int Z)> map)
        {
            for (int u = 0; u < n; u++)
            {
                for (int v = 0; v < n; v++)
                {
                    (int ax, int ay, int az) = map(u, v);
                    (int bx, int by, int bz) = map(u + 1, v);
                    (int cx, int cy, int cz) = map(u + 1, v + 1);
                    (int dx, int dy, int dz) = map(u, v + 1);
                    ushort i0 = (ushort)GetVertex(ax, ay, az);
                    ushort i1 = (ushort)GetVertex(bx, by, bz);
                    ushort i2 = (ushort)GetVertex(cx, cy, cz);
                    ushort i3 = (ushort)GetVertex(dx, dy, dz);
                    indices.Add(i0);
                    indices.Add(i1);
                    indices.Add(i2);
                    indices.Add(i0);
                    indices.Add(i2);
                    indices.Add(i3);
                }
            }
        }

        AddFace((u, v) => (n, u, v));
        AddFace((u, v) => (0, v, u));
        AddFace((u, v) => (v, n, u));
        AddFace((u, v) => (u, 0, v));
        AddFace((u, v) => (u, v, n));
        AddFace((u, v) => (v, u, 0));

        return EncodeCubeStreams(positions, normals, indices);
    }

    private static (FigureMeshLayout Layout, byte[][] Streams) EncodeCubeStreams(
        List<NumVec3> positions,
        List<NumVec3> normals,
        List<ushort> indices
    )
    {
        const int stride = 48;
        byte[] vb = new byte[positions.Count * stride];
        using (var ms = new MemoryStream(vb))
        using (var writer = new BinaryWriter(ms))
        {
            for (int i = 0; i < positions.Count; i++)
            {
                NumVec3 p = positions[i];
                NumVec3 norm = normals[i];
                writer.Write(p.X);
                writer.Write(p.Y);
                writer.Write(p.Z);
                writer.Write(norm.X);
                writer.Write(norm.Y);
                writer.Write(norm.Z);
                writer.Write(1f);
                writer.Write(0f);
                writer.Write(0f);
                writer.Write(1f);
                writer.Write((float)i / positions.Count);
                writer.Write(0.5f);
            }
        }

        byte[] ib = new byte[indices.Count * 2];
        Buffer.BlockCopy(indices.ToArray(), 0, ib, 0, ib.Length);
        var layout = new FigureMeshLayout(
            vertexCount: positions.Count,
            channels:
            [
                new(0, 0, stride, 3, false),
                new(0, 12, stride, 3, false),
                new(0, 24, stride, 4, false),
                new(0, 40, stride, 2, false),
            ],
            slots: [new(0, indices.Count, 0, 0, positions.Count)],
            streams: 1,
            logicalBytes: [vb.Length, ib.Length],
            wide: false,
            bounds: new Bounds(UnityEngine.Vector3.zero, new UnityEngine.Vector3(3f, 3f, 3f)),
            signature: [9, 8, 7, 6]
        );
        return (layout, [vb, ib]);
    }

    private static void PumpUntil(AsyncMeshLodRuntime runtime, int frame, Func<bool> done)
    {
        for (int i = 0; i < 200; i++)
        {
            runtime.Pump(frame);
            if (done())
            {
                return;
            }

            Thread.Sleep(10);
        }
    }

    private static FigureMeshLayout FakeLayout() =>
        new(
            vertexCount: 3,
            channels:
            [
                new(0, 0, 48, 3, false),
                new(0, 12, 48, 3, false),
                new(0, 24, 48, 4, false),
                new(0, 40, 48, 2, false),
            ],
            slots: [new(0, 3, 0, 0, 3)],
            streams: 1,
            logicalBytes: [144, 6],
            wide: false,
            bounds: new Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one),
            signature: [1, 2, 3, 4]
        );

    private static void SeedCache(
        string directory,
        MeshSourceIdentity identity,
        FigureMeshLayout layout,
        FigureLodKind kind
    )
    {
        var geometry = new FigureGeometry(
            [
                new(
                    new NumVec3(0, 0, 0),
                    NumVec3.UnitZ,
                    new NumVec4(1, 0, 0, 1),
                    new NumVec2(0, 0)
                ),
                new(
                    new NumVec3(1, 0, 0),
                    NumVec3.UnitZ,
                    new NumVec4(1, 0, 0, 1),
                    new NumVec2(1, 0)
                ),
                new(
                    new NumVec3(0, 1, 0),
                    NumVec3.UnitZ,
                    new NumVec4(1, 0, 0, 1),
                    new NumVec2(0, 1)
                ),
            ],
            [0, 1, 2],
            [new(0, 3, 0, 0, 3)]
        );
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8);
        writer.Write(identity.Build);
        writer.Write(identity.AssetId);
        writer.Write(identity.Variant);
        writer.Write(identity.Node);
        byte[] sig = layout.Signature.ToArray();
        writer.Write(sig.Length);
        writer.Write(sig);
        byte[] immutable = data.ToArray();
        byte[] key = FigureCacheFormat.GeometryKey([immutable], kind);
        new FigureDiskCache(directory).Write(geometry, kind, key, immutable);
    }
}
