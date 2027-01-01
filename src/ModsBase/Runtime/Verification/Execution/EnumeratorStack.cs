using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DojinshiShop.ModsBase.Runtime.Verification;

internal sealed class EnumeratorStack : IDisposable
{
    private readonly Stack<IEnumerator> _stack = new();

    internal void Start(Func<IEnumerator> factory)
    {
        if (_stack.Count != 0)
            throw new InvalidOperationException("A check is already active.");
        _stack.Push(factory() ?? throw new InvalidOperationException("Missing check enumerator."));
    }

    internal bool Step(Action guard)
    {
        while (_stack.TryPeek(out IEnumerator frame))
        {
            guard();
            if (!frame.MoveNext())
            {
                DisposeFrame(_stack.Pop());
                continue;
            }

            switch (frame.Current)
            {
                case null:
                    return true;
                case IEnumerator nested when !_stack.Contains(nested):
                    _stack.Push(nested);
                    break;
                default:
                    throw new InvalidOperationException(
                        "Verification checks must yield frames or nested enumerators."
                    );
            }
        }
        return false;
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Unwind every child and parent even when disposal fails."
    )]
    [SuppressMessage(
        "Design",
        "CA1065",
        Justification = "The runner records aggregate verification cleanup failures."
    )]
    public void Dispose()
    {
        var failures = new List<Exception>();
        while (_stack.TryPop(out IEnumerator frame))
        {
            try
            {
                DisposeFrame(frame);
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }
        if (failures.Count != 0)
            throw new AggregateException("Verification unwind failed.", failures);
    }

    private static void DisposeFrame(IEnumerator frame) => (frame as IDisposable)?.Dispose();
}
