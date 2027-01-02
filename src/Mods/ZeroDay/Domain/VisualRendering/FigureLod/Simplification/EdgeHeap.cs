using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

[StructLayout(LayoutKind.Auto)]
internal readonly record struct MeshEdge(int A, int B)
{
    internal int A { get; } = A;
    internal int B { get; } = B;

    internal static MeshEdge Of(int a, int b) => a < b ? new(a, b) : new(b, a);
}

internal enum CollapseMode
{
    None = 0,
    Free = 1,
    KeepA = 2,
    KeepB = 3,
}

[StructLayout(LayoutKind.Auto)]
internal readonly record struct EdgeCandidate(
    MeshEdge Edge,
    double Error,
    float T,
    CollapseMode Mode
)
{
    internal MeshEdge Edge { get; } = Edge;
    internal double Error { get; } = Error;
    internal float T { get; } = T;
    internal CollapseMode Mode { get; } = Mode;

    internal bool Before(EdgeCandidate other)
    {
        int order = Error.CompareTo(other.Error);
        if (order != 0)
        {
            return order < 0;
        }

        return Edge.A == other.Edge.A ? Edge.B < other.Edge.B : Edge.A < other.Edge.A;
    }
}

internal sealed class EdgeHeap
{
    private readonly List<EdgeCandidate> _entries = [];
    private readonly Dictionary<MeshEdge, int> _positions = [];

    internal int Count => _entries.Count;

    internal void Set(EdgeCandidate candidate)
    {
        if (!_positions.TryGetValue(candidate.Edge, out int index))
        {
            index = Count;
            _positions.Add(candidate.Edge, index);
            _entries.Add(candidate);
        }

        _entries[index] = candidate;
        Repair(index);
    }

    internal EdgeCandidate Pop()
    {
        EdgeCandidate candidate = _entries[0];
        Remove(candidate.Edge);
        return candidate;
    }

    internal void Remove(MeshEdge edge)
    {
        if (!_positions.Remove(edge, out int index))
        {
            return;
        }

        int last = Count - 1;
        EdgeCandidate replacement = _entries[last];
        _entries.RemoveAt(last);
        if (index != last)
        {
            _entries[index] = replacement;
            _positions[replacement.Edge] = index;
            Repair(index);
        }
    }

    private void Repair(int index)
    {
        while (index > 0)
        {
            int parent = (index - 1) / 2;
            if (!_entries[index].Before(_entries[parent]))
            {
                break;
            }

            Swap(index, parent);
            index = parent;
        }

        while (index * 2 + 1 < Count)
        {
            int left = index * 2 + 1;
            int right = left + 1;
            int first = right < Count && _entries[right].Before(_entries[left]) ? right : left;
            if (!_entries[first].Before(_entries[index]))
            {
                break;
            }

            Swap(index, first);
            index = first;
        }
    }

    private void Swap(int a, int b)
    {
        (_entries[a], _entries[b]) = (_entries[b], _entries[a]);
        _positions[_entries[a].Edge] = a;
        _positions[_entries[b].Edge] = b;
    }
}
