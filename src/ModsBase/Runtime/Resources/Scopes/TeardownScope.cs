using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DojinshiShop.ModsBase.Runtime.Resources.Scopes;

public sealed class TeardownScope : IDisposable
{
    private readonly Stack<Action> _callbacks = [];
    private bool _disposed;

    internal int PendingCount => _callbacks.Count;

    public void Register(Action cleanup)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(TeardownScope));
        }

        if (cleanup is null)
        {
            throw new ArgumentNullException(nameof(cleanup));
        }

        _callbacks.Push(cleanup);
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "All cleanup callbacks run even when a prior callback fails."
    )]
    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "Explicit shutdown aggregates cleanup failures for the caller to quarantine."
    )]
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        List<Exception>? errors = null;
        while (_callbacks.TryPop(out Action cleanup))
        {
            try
            {
                cleanup();
            }
            catch (Exception error)
            {
                (errors ??= []).Add(error);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("Scoped cleanup failed.", errors);
        }
    }
}
