using System;
using System.Collections;
using System.Collections.Generic;

namespace DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;

internal interface IFrozenDictionaryView
{
    IDictionary InnerDictionary { get; }
}

internal sealed class FrozenListView<T> : IReadOnlyList<T>, ICollection
{
    internal static FrozenListView<T> Empty { get; } = new(Array.Empty<T>());

    private readonly T[] _items;
    private readonly object _syncRoot = new();

    internal FrozenListView(T[] items) => _items = items;

    internal static FrozenListView<T> Wrap(T[] items) => items.Length == 0 ? Empty : new(items);

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => _syncRoot;

    void ICollection.CopyTo(Array array, int index) => _items.CopyTo(array, index);

    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < _items.Length; i++)
        {
            yield return _items[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class FrozenDictionaryView<TKey, TValue>
    : IReadOnlyDictionary<TKey, TValue>,
        ICollection,
        IFrozenDictionaryView
    where TKey : notnull
{
    private readonly IDictionary<TKey, TValue> _inner;
    private readonly object _syncRoot = new();
    private readonly KeyView _keys;
    private readonly ValueView _values;

    internal FrozenDictionaryView(IDictionary<TKey, TValue> inner)
    {
        _inner = inner;
        _keys = new KeyView(inner);
        _values = new ValueView(inner);
    }

    IDictionary IFrozenDictionaryView.InnerDictionary => (IDictionary)_inner;

    public int Count => _inner.Count;

    public TValue this[TKey key] => _inner[key];

    public IEnumerable<TKey> Keys => _keys;

    public IEnumerable<TValue> Values => _values;

    public bool ContainsKey(TKey key) => _inner.ContainsKey(key);

    public bool TryGetValue(TKey key, out TValue value) => _inner.TryGetValue(key, out value!);

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => _syncRoot;

    void ICollection.CopyTo(Array array, int index) => ((ICollection)_inner).CopyTo(array, index);

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        foreach (KeyValuePair<TKey, TValue> pair in _inner)
        {
            yield return pair;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class KeyView(IDictionary<TKey, TValue> inner)
        : IReadOnlyCollection<TKey>,
            ICollection
    {
        private readonly object _syncRoot = new();

        public int Count => inner.Count;

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => _syncRoot;

        void ICollection.CopyTo(Array array, int index) =>
            ((ICollection)inner.Keys).CopyTo(array, index);

        public IEnumerator<TKey> GetEnumerator()
        {
            foreach (TKey key in inner.Keys)
            {
                yield return key;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ValueView(IDictionary<TKey, TValue> inner)
        : IReadOnlyCollection<TValue>,
            ICollection
    {
        private readonly object _syncRoot = new();

        public int Count => inner.Count;

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => _syncRoot;

        void ICollection.CopyTo(Array array, int index) =>
            ((ICollection)inner.Values).CopyTo(array, index);

        public IEnumerator<TValue> GetEnumerator()
        {
            foreach (TValue value in inner.Values)
            {
                yield return value;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
