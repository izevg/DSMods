using System;
using System.Collections.Generic;
using System.Diagnostics;
using DojinshiShop.ModsBase.Domain.Geometry.Simplification;
using UnityEngine;
using UnityEngine.Rendering;

namespace DojinshiShop.ModsBase.Runtime.Rendering.Lod;

internal sealed class FigureReadback(int ticket, FigureMeshLayout layout) : IMeshReadbackSession
{
    private readonly byte[][] _streams = new byte[layout.Streams + 1][];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private int _pending;
    private bool _submitted;
    private bool _failed;
    private bool _cancelled;
    private Action? _onCancelled;

    public int Ticket { get; } = ticket;
    public bool Submitted => _submitted;
    public IReadOnlyList<byte[]>? Data => !_failed && _pending == 0 ? _streams : null;
    public bool Failed => _failed || (_pending > 0 && _watch.Elapsed > FigureLodPolicy.Timeout);
    public long ElapsedMs => _watch.ElapsedMilliseconds;

    public bool Request(Mesh mesh, Func<bool>? beforeSubmit = null)
    {
        var buffers = new GraphicsBuffer?[layout.Streams + 1];
        try
        {
            if (!AcquireBuffers(mesh, buffers) || (beforeSubmit is not null && !beforeSubmit()))
            {
                return false;
            }

            SubmitBuffers(buffers);
            return true;
        }
        catch (Exception error)
            when (error
                    is UnityException
                        or ArgumentException
                        or InvalidOperationException
                        or NotSupportedException
                        or OverflowException
            )
        {
            _failed = true;
            return false;
        }
        finally
        {
            foreach (GraphicsBuffer? buffer in buffers)
            {
                buffer?.Dispose();
            }
        }
    }

    private bool AcquireBuffers(Mesh mesh, GraphicsBuffer?[] buffers)
    {
        long bytes = 0;
        for (int i = 0; i < buffers.Length; i++)
        {
            GraphicsBuffer buffer =
                i == layout.Streams ? mesh.GetIndexBuffer() : mesh.GetVertexBuffer(i);
            buffers[i] = buffer;
            if (buffer == null || !buffer.IsValid())
            {
                return false;
            }

            long length = checked((long)buffer.count * buffer.stride);
            if (
                length < layout.LogicalBytes[i]
                || length > FigureLodPolicy.InputLimit
                || bytes + length > FigureLodPolicy.InputLimit
            )
            {
                return false;
            }

            bytes += length;
        }

        return true;
    }

    private void SubmitBuffers(GraphicsBuffer?[] buffers)
    {
        for (int i = 0; i < buffers.Length; i++)
        {
            GraphicsBuffer buffer = buffers[i]!;
            int index = i;
            _pending++;
            try
            {
                AsyncGPUReadback.Request(buffer, request => Complete(request, buffer, index));
            }
            catch
            {
                _pending--;
                throw;
            }

            _submitted = true;
            buffers[i] = null;
        }
    }

    public void Cancel(Action? released)
    {
        _cancelled = true;
        _onCancelled = released;
        ReleaseCancellation();
    }

    private void ReleaseCancellation()
    {
        if (_pending == 0 && _onCancelled is { } released)
        {
            _onCancelled = null;
            released();
        }
    }

    private void Complete(AsyncGPUReadbackRequest request, GraphicsBuffer buffer, int index)
    {
        try
        {
            if (_cancelled)
            {
                return;
            }

            if (!request.done || request.hasError || _watch.Elapsed > FigureLodPolicy.Timeout)
            {
                _failed = true;
                return;
            }

            var data = request.GetData<byte>();
            long expected = (long)buffer.count * buffer.stride;
            int length = data.Length;
            if (
                length != expected
                || length < layout.LogicalBytes[index]
                || length > FigureLodPolicy.InputLimit
            )
            {
                _failed = true;
                return;
            }

            var bytes = new byte[length];
            Unity.Collections.NativeArray<byte>.Copy(data, bytes, length);
            _streams[index] = bytes;
        }
        catch (Exception error)
            when (error
                    is UnityException
                        or ArgumentException
                        or InvalidOperationException
                        or NotSupportedException
            )
        {
            _failed = true;
        }
        finally
        {
            _pending--;
            buffer.Dispose();
            ReleaseCancellation();
        }
    }
}
