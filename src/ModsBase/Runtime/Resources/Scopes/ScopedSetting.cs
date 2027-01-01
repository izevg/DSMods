using System;
using System.Collections.Generic;

namespace DojinshiShop.ModsBase.Runtime.Resources.Scopes;

public sealed class ScopedSetting<T>(Func<T> read, Action<T> write)
{
    private Claim? _claim;

    public void Apply(TeardownScope scope, object owner, long epoch, T value)
    {
        T current = read();
        if (_claim is { } claim && claim.Matches(owner, epoch))
        {
            claim.PrepareWrite(current, value);
        }
        else
        {
            T prior = _claim is { } previous && previous.Owns(current) ? previous.Prior : current;
            var next = new Claim(owner, epoch, prior, value);
            scope.Register(() => Restore(next));
            _claim = next;
        }

        write(value);
    }

    private void Restore(Claim claim)
    {
        if (!ReferenceEquals(_claim, claim))
        {
            return;
        }

        _claim = null;
        if (claim.Owns(read()))
        {
            write(claim.Prior);
        }
    }

    private sealed class Claim(object owner, long epoch, T prior, T applied)
    {
        private T _applied = applied;

        internal T Prior { get; private set; } = prior;

        internal bool Matches(object candidate, long candidateEpoch) =>
            ReferenceEquals(owner, candidate) && epoch == candidateEpoch;

        internal bool Owns(T current) => EqualityComparer<T>.Default.Equals(current, _applied);

        internal void PrepareWrite(T current, T value)
        {
            if (!Owns(current))
            {
                Prior = current;
            }

            _applied = value;
        }
    }
}
