using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Sdk.Events;

namespace DojinshiShop.ModsBase.Domain.Sdk;

internal static class SnapshotList
{
    internal static IReadOnlyList<T> Copy<T>(IReadOnlyList<T>? source)
    {
        if (source is null || source.Count == 0)
        {
            return ImmutableList<T>.Empty;
        }

        var copy = new T[source.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = source[i];
        }

        return new ImmutableList<T>(copy);
    }

    private sealed class ImmutableList<T>(T[] items) : IReadOnlyList<T>, ICollection
    {
        internal static ImmutableList<T> Empty { get; } = new(Array.Empty<T>());

        private readonly object _syncRoot = new();

        public int Count => items.Length;

        public T this[int index] => items[index];

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => _syncRoot;

        void ICollection.CopyTo(Array array, int index) => items.CopyTo(array, index);

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < items.Length; i++)
            {
                yield return items[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Handle(long Epoch, int Slot, int Generation)
{
    public long Epoch { get; } = Epoch;
    public int Slot { get; } = Slot;
    public int Generation { get; } = Generation;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct WorldKey(long Epoch)
{
    public long Epoch { get; } = Epoch;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Revision(Handle Target, long Value)
{
    public Handle Target { get; } = Target;
    public long Value { get; } = Value;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Pose(Vector3 Position, float YawDegrees)
{
    public Vector3 Position { get; } = Position;
    public float YawDegrees { get; } = YawDegrees;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Area(Vector3 Min, Vector3 Max)
{
    public Vector3 Min { get; } = Min;
    public Vector3 Max { get; } = Max;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Item(NamespacedId Product, int Variant, int Count)
{
    public NamespacedId Product { get; } = Product;
    public int Variant { get; } = Variant;
    public int Count { get; } = Count;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Weight(NamespacedId Entry, double Value)
{
    public NamespacedId Entry { get; } = Entry;
    public double Value { get; } = Value;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TextRef(NamespacedId Key, string Fallback)
{
    public NamespacedId Key { get; } = Key;
    public string Fallback { get; } = Fallback ?? string.Empty;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Asset(NamespacedId Key)
{
    public NamespacedId Key { get; } = Key;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Choice(NamespacedId Key, TextRef Label, NamespacedId Next)
{
    public NamespacedId Key { get; } = Key;
    public TextRef Label { get; } = Label;
    public NamespacedId Next { get; } = Next;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Change(NamespacedId Kind, Revision Revision)
{
    public NamespacedId Kind { get; } = Kind;
    public Revision Revision { get; } = Revision;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct Intent(NamespacedId Operation, Handle Actor, Handle Target)
    : ICancellableEvent
{
    public NamespacedId Operation { get; } = Operation;
    public Handle Actor { get; } = Actor;
    public Handle Target { get; } = Target;
}

/// <summary>
/// Decision returned by input routing and focus dispatch pipelines.
/// </summary>
/// <remarks>
/// Shared across <c>World.IInspection.Route</c> (B04) and <c>Presentation.IInputFocus.Dispatch</c> (C05)
/// so native inspect, remote, and modal input arbitration return one immutable value contract.
/// </remarks>
[StructLayout(LayoutKind.Auto)]
public readonly record struct InputDecision(bool Consumed, NamespacedId? NextAction)
{
    public bool Consumed { get; } = Consumed;
    public NamespacedId? NextAction { get; } = NextAction;
}
