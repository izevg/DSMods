using System;
using System.Collections.Generic;
using System.Linq;
using Hshop.Tcg;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal sealed class CreditJournal
{
    private readonly TcgCollection _collection;
    private readonly string[] _pullKeys;
    private readonly Dictionary<string, CardBalance> _balances;
    private readonly List<TcgCollection.Entry> _owned;
    private readonly List<string> _fresh;
    private readonly List<string> _recent;
    private readonly CardEntry[] _ownedBefore;
    private readonly string[] _freshBefore;
    private readonly HashSet<string> _freshAdditions;
    private readonly string[] _recentBefore;
    private readonly int _opened;
    private VerifiedCredit? _verified;

    internal CreditJournal(TcgCollection collection, TcgPull[] pulls)
    {
        _collection = collection;
        _owned = collection.owned;
        _recent = collection.recent;
        _fresh = collection.fresh;
        _opened = collection.packsOpened;
        _recentBefore = _recent.ToArray();
        _freshBefore = _fresh.ToArray();
        _ownedBefore = _owned
            .Select(entry => new CardEntry(entry, entry.key, entry.count))
            .ToArray();
        _pullKeys = pulls.Select(pull => pull.Key).ToArray();
        _balances = _pullKeys
            .GroupBy(key => key, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => new CardBalance(
                    _owned.SingleOrDefault(entry => Equal(entry.key, group.Key)),
                    group.Count()
                ),
                StringComparer.Ordinal
            );

        if (
            _opened < 0
            || _opened == int.MaxValue
            || _balances.Values.Any(balance =>
                balance.Count < 0 || balance.Count > int.MaxValue - balance.Pulls
            )
        )
        {
            throw new InvalidOperationException(
                "The TCG collection cannot accept this pack credit."
            );
        }

        _freshAdditions = _balances
            .Keys.Where(key =>
                !_freshBefore.Contains(key, StringComparer.Ordinal) && !collection.Owns(key)
            )
            .ToHashSet(StringComparer.Ordinal);
    }

    private bool SameLists =>
        ReferenceEquals(_owned, _collection.owned)
        && ReferenceEquals(_recent, _collection.recent)
        && ReferenceEquals(_fresh, _collection.fresh);

    internal bool HasExactCredit() =>
        SameLists
        && _collection.packsOpened == _opened + 1
        && MatchesCredit(_pullKeys.Length)
        && MatchesOwnedOrder()
        && _fresh.SequenceEqual(
            _freshBefore.Concat(
                _pullKeys.Where(_freshAdditions.Contains).Distinct(StringComparer.Ordinal)
            ),
            StringComparer.Ordinal
        );

    private bool MatchesOwnedOrder()
    {
        string[] appended = _pullKeys
            .Where(key => _balances[key].Entry is null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (_owned.Count != _ownedBefore.Length + appended.Length)
        {
            return false;
        }

        for (int i = 0; i < _ownedBefore.Length; i++)
        {
            CardEntry before = _ownedBefore[i];
            TcgCollection.Entry after = _owned[i];
            if (
                !ReferenceEquals(before.Entry, after)
                || !Equal(before.Key, after.key)
                || after.count
                    != before.Count
                        + (
                            _balances.TryGetValue(before.Key, out CardBalance balance)
                                ? balance.Pulls
                                : 0
                        )
            )
            {
                return false;
            }
        }

        return _owned
            .Skip(_ownedBefore.Length)
            .Select(entry => entry.key)
            .SequenceEqual(appended, StringComparer.Ordinal);
    }

    private bool MatchesCredit(int amount)
    {
        IEnumerable<string> expectedRecent =
            amount == 0
                ? _recentBefore
                : _pullKeys.Take(amount).Reverse().Concat(_recentBefore).Take(30);
        if (!_recent.SequenceEqual(expectedRecent, StringComparer.Ordinal))
        {
            return false;
        }

        var credits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string key in _pullKeys.Take(amount))
        {
            credits[key] = credits.GetValueOrDefault(key) + 1;
        }

        return _balances.All(pair =>
            MatchesBalance(pair.Key, pair.Value, credits.GetValueOrDefault(pair.Key))
        );
    }

    private bool MatchesBalance(string key, CardBalance before, int credit)
    {
        TcgCollection.Entry[] entries = _owned.Where(entry => Equal(entry.key, key)).ToArray();
        if (before.Entry is null && credit == 0)
        {
            return entries.Length == 0;
        }

        return entries.Length == 1
            && (before.Entry is null || ReferenceEquals(entries[0], before.Entry))
            && entries[0].count == before.Count + credit;
    }

    internal void RollBack()
    {
        if (_verified is { } verified)
        {
            ReconcileVerifiedCredit(verified);
            return;
        }

        int credited = FindOwnedCredit();
        HashSet<string> freshCredit = new(_pullKeys.Take(credited), StringComparer.Ordinal);
        foreach (string key in freshCredit)
        {
            CardBalance old = _balances[key];
            if (old.Entry is null)
            {
                _owned.RemoveAll(entry => Equal(entry.key, key));
            }
            else
            {
                old.Entry.count = old.Count;
            }
        }

        foreach (string key in freshCredit.Where(_freshAdditions.Contains))
        {
            int index = _fresh.FindIndex(current => Equal(current, key));
            if (index >= 0)
            {
                _fresh.RemoveAt(index);
            }
        }
        _collection.packsOpened = _opened;
        _recent.Clear();
        _recent.AddRange(_recentBefore);
        if (!SameLists || !MatchesCredit(0))
        {
            throw new InvalidOperationException("TCG rollback could not confirm zero net credit.");
        }
    }

    internal void RecordVerifiedCredit() =>
        _verified = new(
            _owned
                .Where(entry => _balances.ContainsKey(entry.key))
                .Select(entry => new CardEntry(entry, entry.key, entry.count))
                .ToArray(),
            _fresh.ToArray(),
            _recent.ToArray()
        );

    private void ReconcileVerifiedCredit(VerifiedCredit credit)
    {
        if (ReferenceEquals(_owned, _collection.owned))
        {
            foreach (CardEntry written in credit.Entries)
            {
                RestoreEntry(written);
            }
        }

        RestoreSequence(_collection.fresh, _fresh, credit.Fresh, _freshBefore);
        RestoreSequence(_collection.recent, _recent, credit.Recent, _recentBefore);
        if (_collection.packsOpened == _opened + 1)
        {
            _collection.packsOpened = _opened;
        }

        if (!SameLists || !MatchesCredit(0))
        {
            throw new InvalidOperationException("TCG rollback could not confirm zero net credit.");
        }
    }

    private void RestoreEntry(CardEntry written)
    {
        TcgCollection.Entry row = written.Entry;
        if (!Equal(row.key, written.Key) || row.count != written.Count || !_owned.Contains(row))
        {
            return;
        }

        CardBalance before = _balances[written.Key];
        if (before.Entry is null)
        {
            _owned.Remove(row);
        }
        else
        {
            row.count = before.Count;
        }
    }

    private static void RestoreSequence(
        List<string> current,
        List<string> target,
        string[] written,
        string[] prior
    )
    {
        if (
            ReferenceEquals(current, target)
            && target.SequenceEqual(written, StringComparer.Ordinal)
        )
        {
            target.Clear();
            target.AddRange(prior);
        }
    }

    private int FindOwnedCredit()
    {
        if (SameLists && _collection.packsOpened == _opened + 1 && MatchesCredit(_pullKeys.Length))
        {
            return _pullKeys.Length;
        }

        if (SameLists && _collection.packsOpened == _opened)
        {
            for (int credited = 0; credited <= _pullKeys.Length; credited++)
            {
                if (MatchesCredit(credited))
                {
                    return credited;
                }
            }
        }

        throw new InvalidOperationException(
            "TCG credit reconciliation could not prove ownership of the changed balances."
        );
    }

    private static bool Equal(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    private sealed record CardEntry(TcgCollection.Entry Entry, string Key, int Count);

    private sealed record VerifiedCredit(CardEntry[] Entries, string[] Fresh, string[] Recent);

    private sealed class CardBalance(TcgCollection.Entry? entry, int pulls)
    {
        internal TcgCollection.Entry? Entry { get; } = entry;
        internal int Count { get; } = entry?.count ?? 0;
        internal int Pulls { get; } = pulls;
    }
}

internal sealed class PromoDebit
{
    private readonly TcgCollection _collection;
    private readonly string _setId;
    private readonly List<TcgCollection.Entry> _promos;
    private readonly TcgCollection.Entry? _entry;
    private readonly int _count;
    private readonly int _index;
    private bool _attempted;

    internal PromoDebit(TcgCollection collection, string setId)
    {
        _collection = collection;
        _setId = setId;
        _promos = collection.promoPacks;
        _entry = Find();
        _count = _entry?.count ?? 0;
        _index = _entry is null ? -1 : _promos.IndexOf(_entry);
    }

    private TcgCollection.Entry? Find() =>
        _promos.SingleOrDefault(entry =>
            string.Equals(entry.key, _setId, StringComparison.Ordinal)
        );

    internal bool HasDebit =>
        ReferenceEquals(_collection.promoPacks, _promos)
        && _entry is not null
        && _count > 0
        && _entry.count == _count - 1
        && ReferenceEquals(Find(), _count == 1 ? null : _entry);

    internal bool TryReserve()
    {
        if (_count <= 0)
        {
            return false;
        }

        _attempted = true;
        return _collection.TakePromo(_setId) && HasDebit;
    }

    internal void Refund()
    {
        if (!_attempted || (_entry?.count == _count && ReferenceEquals(Find(), _entry)))
        {
            return;
        }

        if (!HasDebit)
        {
            throw new InvalidOperationException(
                "TCG promo reconciliation could not prove ownership of the debit."
            );
        }

        _entry!.count = _count;
        if (_count == 1)
        {
            _promos.Insert(Math.Min(_index, _promos.Count), _entry);
        }
    }
}
