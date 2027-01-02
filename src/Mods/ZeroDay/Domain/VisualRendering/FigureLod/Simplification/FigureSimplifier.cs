using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

public static class FigureSimplifier
{
    public static FigureGeometry? Reduce(
        FigureGeometry source,
        FigureLodKind kind,
        CancellationToken cancellation = default
    )
    {
        try
        {
            var work = new FigureWork(cancellation);
            work.Tick();
            bool visual = kind == FigureLodKind.VisualLod1;
            if (!source.IsValid(visual: true) || !FitsWorkLimit(source))
            {
                return null;
            }

            var mesh = new SimplificationMesh(source, visual, work);
            if (!visual && !mesh.IsClosed())
            {
                FigureGeometry? shell = VoxelShell.Build(source, work);
                if (shell is null || !FitsWorkLimit(shell))
                {
                    return null;
                }

                mesh = new SimplificationMesh(shell, visual: false, work);
                if (!mesh.IsClosed())
                {
                    return null;
                }
            }

            int input = source.Indices.Length / 3;
            int target = visual ? (int)Math.Round(input * 0.18d) : 900;
            int min = visual ? (int)Math.Ceiling(input * 0.15d) : 600;
            int max = visual ? (int)Math.Floor(input * 0.20d) : 1200;
            mesh.Simplify(Math.Max(target, min));
            return mesh.Count >= min && mesh.Count <= max && (visual || mesh.IsClosed())
                ? mesh.Export()
                : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public static bool IsClosed(FigureGeometry geometry) =>
        geometry.IsValid(visual: false)
        && FitsWorkLimit(geometry)
        && new SimplificationMesh(geometry, visual: false, new FigureWork(default)).IsClosed();

    private static bool FitsWorkLimit(FigureGeometry mesh) =>
        352L * mesh.Vertices.Length + 416L * (mesh.Indices.Length / 3) <= FigureLodPolicy.WorkLimit;
}

internal sealed class SimplificationMesh
{
    private enum EdgeKind
    {
        NonManifold = 0,
        OpenBoundary = 1,
        MaterialBoundary = 2,
        Seam = 3,
        Interior = 4,
    }

    private enum PointConstraint
    {
        Interior = 0,
        SmoothSeam = 1,
        SeamJunction = 2,
        SmoothMaterial = 3,
        MaterialJunction = 4,
        SmoothOpen = 5,
        OpenJunction = 6,
        NonManifold = 7,
    }

    private sealed class Point(Vector3 position)
    {
        internal Vector3 Position = position;
        internal Quadric Error;
        internal readonly HashSet<int> Faces = [];
    }

    [StructLayout(LayoutKind.Auto)]
    private struct NeighborEdge
    {
        internal int Count;
        internal int Slot;
        internal int VertexAtPoint;
        internal bool DifferentSlot;
        internal bool Seam;
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Face(int a, int b, int c, int slot, sbyte uvSign)
    {
        internal int A = a;
        internal int B = b;
        internal int C = c;
        internal readonly int Slot = slot;
        internal readonly sbyte UvSign = uvSign;
        internal bool Removed;
    }

    private readonly FigureWork _work;
    private readonly bool _visual;
    private readonly Point[] _points;
    private readonly FigureVertex[] _vertices;
    private readonly int[] _weld;
    private readonly Face[] _faces;
    private readonly int[] _slotCounts;
    private readonly Vector3 _origin;
    private readonly float _scale;
    private readonly EdgeHeap _heap = new();
    private readonly HashSet<MeshEdge> _dirtyEdges = [];
    private readonly HashSet<int> _neighbors = [];
    private readonly HashSet<int> _incident = [];
    private readonly Dictionary<int, int> _pairs = [];
    private readonly Dictionary<int, FigureVertex> _interpolated = [];
    private readonly List<int> _removed = [];
    private readonly HashSet<(int, int, int)> _faceKeys = [];
    private readonly Dictionary<int, NeighborEdge> _neighborEdges = [];

    internal SimplificationMesh(FigureGeometry mesh, bool visual, FigureWork work)
    {
        _work = work;
        _visual = visual;
        _vertices = mesh.Vertices.ToArray();
        _weld = new int[_vertices.Length];
        _origin = _vertices[0].Position;
        Vector3 min = _origin;
        Vector3 max = _origin;
        foreach (FigureVertex v in _vertices)
        {
            _work.Tick();
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }

        _origin = (min + max) * 0.5f;
        _scale = (max - min).Length();
        if (!(_scale > 0) || !float.IsFinite(_scale))
        {
            throw new OperationCanceledException();
        }

        var weldByPosition = new Dictionary<Vector3, int>();
        var points = new List<Point>();
        for (int i = 0; i < _vertices.Length; i++)
        {
            _work.Tick();
            Vector3 position = _vertices[i].Position;
            if (!weldByPosition.TryGetValue(position, out int point))
            {
                point = points.Count;
                weldByPosition.Add(position, point);
                points.Add(new((position - _origin) / _scale));
            }

            _weld[i] = point;
        }

        _points = points.ToArray();
        _faces = new Face[mesh.Indices.Length / 3];
        _slotCounts = new int[visual ? mesh.Slots.Length : 1];
        LoadFaces(mesh);
    }

    internal int Count { get; private set; }

    private void LoadFaces(FigureGeometry mesh)
    {
        for (int slot = 0; slot < mesh.Slots.Length; slot++)
        {
            FigureRange range = mesh.Slots[slot];
            for (int i = range.Start; i < range.Start + range.Count; i += 3)
            {
                _work.Tick();
                int id = i / 3;
                int a = mesh.Indices[i];
                int b = mesh.Indices[i + 1];
                int c = mesh.Indices[i + 2];
                float uvArea = _visual
                    ? UvArea(_vertices[a].Uv, _vertices[b].Uv, _vertices[c].Uv)
                    : 0f;
                sbyte uvSign = MathF.Abs(uvArea) > 1e-12f ? (sbyte)MathF.Sign(uvArea) : (sbyte)0;
                var face = new Face(a, b, c, _visual ? slot : 0, uvSign);
                int wa = _weld[a];
                int wb = _weld[b];
                int wc = _weld[c];
                Vector3 normal = Normal(
                    _points[wa].Position,
                    _points[wb].Position,
                    _points[wc].Position
                );
                if (!(normal.LengthSquared() > 1e-22f))
                {
                    face.Removed = true;
                }
                else
                {
                    var unit = Vector3.Normalize(normal);
                    _points[wa].Error.Add(unit, _points[wa].Position);
                    _points[wb].Error.Add(unit, _points[wa].Position);
                    _points[wc].Error.Add(unit, _points[wa].Position);
                    Attach(id, face);
                    _slotCounts[face.Slot]++;
                    Count++;
                }

                _faces[id] = face;
            }
        }
    }

    private static Vector3 Normal(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross(b - a, c - a);

    private void Attach(int id, Face face)
    {
        _points[_weld[face.A]].Faces.Add(id);
        _points[_weld[face.B]].Faces.Add(id);
        _points[_weld[face.C]].Faces.Add(id);
    }

    private void Detach(int id, Face face)
    {
        _points[_weld[face.A]].Faces.Remove(id);
        _points[_weld[face.B]].Faces.Remove(id);
        _points[_weld[face.C]].Faces.Remove(id);
    }

    internal bool IsClosed()
    {
        var fan = new HashSet<int>();
        var queue = new Queue<int>();
        for (int point = 0; point < _points.Length; point++)
        {
            _work.Tick();
            HashSet<int> faces = _points[point].Faces;
            if (faces.Count == 0)
            {
                continue;
            }

            fan.Clear();
            foreach (int first in faces)
            {
                queue.Enqueue(first);
                fan.Add(first);
                break;
            }

            while (queue.Count > 0)
            {
                _work.Tick();
                Face face = _faces[queue.Dequeue()];
                Rotate(face, point, out _, out int otherA, out int otherB);
                if (
                    !Opposite(faces, point, _weld[otherA], otherA, otherB, fan, queue)
                    || !Opposite(faces, point, _weld[otherB], otherA, otherB, fan, queue)
                )
                {
                    return false;
                }
            }

            if (fan.Count != faces.Count)
            {
                return false;
            }
        }

        return Count > 0;
    }

    private bool Opposite(
        HashSet<int> faces,
        int point,
        int other,
        int a,
        int b,
        HashSet<int> reached,
        Queue<int> queue
    )
    {
        int links = 0;
        int opposite = -1;
        bool outgoing = _weld[a] == other;
        foreach (int id in faces)
        {
            Rotate(_faces[id], point, out _, out int next, out int previous);
            bool forward = _weld[next] == other;
            bool backward = _weld[previous] == other;
            if (forward || backward)
            {
                links++;
                if (outgoing ? backward : forward)
                {
                    opposite = id;
                }
            }
        }

        if (links != 2 || opposite < 0 || _weld[a] == _weld[b])
        {
            return false;
        }

        if (reached.Add(opposite))
        {
            queue.Enqueue(opposite);
        }

        return true;
    }

    internal void Simplify(int target)
    {
        MarkEdges();
        while (Count > target)
        {
            int before = Count;
            while (Count > target && _heap.Count > 0)
            {
                _work.Pop();
                EdgeCandidate candidate = _heap.Pop();
                if (TryPrepare(candidate, target, out Vector3 position, out CollapseMode mode))
                {
                    Collapse(candidate.Edge, position, mode);
                }
            }

            if (Count <= target || Count == before)
            {
                break;
            }

            RequeueLiveEdges();
        }
    }

    private void RequeueLiveEdges()
    {
        for (int i = 0; i < _faces.Length; i++)
        {
            _work.Tick();
            if (!_faces[i].Removed)
            {
                AddEdges(_faces[i]);
            }
        }

        RefreshEdges();
    }

    private void MarkEdges()
    {
        for (int i = 0; i < _faces.Length; i++)
        {
            _work.Tick();
            if (!_faces[i].Removed)
            {
                AddEdges(_faces[i]);
            }
        }

        foreach (MeshEdge edge in _dirtyEdges)
        {
            _work.Tick();
            EdgeKind kind = InspectEdge(edge, out int firstFace, out int secondFace);
            if (kind is EdgeKind.OpenBoundary or EdgeKind.MaterialBoundary or EdgeKind.Seam)
            {
                double weight = kind switch
                {
                    EdgeKind.OpenBoundary => 10d,
                    EdgeKind.MaterialBoundary => 4d,
                    _ => 1d,
                };
                AddPreservationPlane(edge, firstFace, weight);
                if (secondFace >= 0)
                {
                    AddPreservationPlane(edge, secondFace, weight);
                }
            }
        }

        RefreshEdges();
    }

    private void AddPreservationPlane(MeshEdge edge, int faceId, double weight)
    {
        Face face = _faces[faceId];
        Vector3 faceNormal = Normal(
            _points[_weld[face.A]].Position,
            _points[_weld[face.B]].Position,
            _points[_weld[face.C]].Position
        );
        if (!(faceNormal.LengthSquared() > 1e-22f))
        {
            return;
        }

        Vector3 edgeVector = _points[edge.B].Position - _points[edge.A].Position;
        Vector3 plane = Vector3.Cross(edgeVector, faceNormal);
        if (!(plane.LengthSquared() > 1e-22f))
        {
            return;
        }

        Vector3 unit = Vector3.Normalize(plane);
        if (!FigureGeometry.Finite(unit))
        {
            return;
        }

        _points[edge.A].Error.Add(unit, _points[edge.A].Position, weight);
        _points[edge.B].Error.Add(unit, _points[edge.A].Position, weight);
    }

    private EdgeKind InspectEdge(MeshEdge edge, out int firstFace, out int secondFace)
    {
        int count = 0;
        int firstSlot = -1;
        int firstA = -1;
        int firstB = -1;
        bool differentSlot = false;
        bool seam = false;
        firstFace = -1;
        secondFace = -1;
        foreach (int id in _points[edge.A].Faces)
        {
            Face face = _faces[id];
            if (!TryEdge(face, edge, out int a, out int b))
            {
                continue;
            }

            if (count == 0)
            {
                firstFace = id;
                firstSlot = face.Slot;
                firstA = a;
                firstB = b;
            }
            else if (count == 1)
            {
                secondFace = id;
                differentSlot = firstSlot != face.Slot;
                seam = _visual && (firstA != a || firstB != b);
            }

            count++;
        }

        if (count == 1)
        {
            return EdgeKind.OpenBoundary;
        }

        if (count != 2)
        {
            return EdgeKind.NonManifold;
        }

        if (differentSlot)
        {
            return EdgeKind.MaterialBoundary;
        }

        return seam ? EdgeKind.Seam : EdgeKind.Interior;
    }

    private PointConstraint ClassifyPoint(int point)
    {
        HashSet<int> faces = _points[point].Faces;
        if (faces.Count == 0)
        {
            return PointConstraint.NonManifold;
        }

        _neighborEdges.Clear();
        foreach (int id in faces)
        {
            Face face = _faces[id];
            Rotate(face, point, out int vp, out int next, out int previous);
            RecordNeighbor(_weld[next], vp, face.Slot);
            RecordNeighbor(_weld[previous], vp, face.Slot);
        }

        int open = 0;
        int material = 0;
        int seam = 0;
        foreach (NeighborEdge stats in _neighborEdges.Values)
        {
            if (stats.Count > 2)
                return PointConstraint.NonManifold;
            if (stats.Count == 1)
                open++;
            else if (stats.DifferentSlot)
                material++;
            else if (stats.Seam)
                seam++;
        }

        return ResolveConstraint(open, material, seam);
    }

    private static PointConstraint ResolveConstraint(int open, int material, int seam)
    {
        if (open > 0)
        {
            return open == 2 && material == 0 && seam == 0
                ? PointConstraint.SmoothOpen
                : PointConstraint.OpenJunction;
        }

        if (material > 0)
        {
            return material == 2 && seam == 0
                ? PointConstraint.SmoothMaterial
                : PointConstraint.MaterialJunction;
        }

        if (seam > 0)
        {
            return seam == 2 ? PointConstraint.SmoothSeam : PointConstraint.SeamJunction;
        }

        return PointConstraint.Interior;
    }

    private void RecordNeighbor(int other, int vp, int slot)
    {
        if (!_neighborEdges.TryGetValue(other, out NeighborEdge stats))
        {
            _neighborEdges.Add(
                other,
                new()
                {
                    Count = 1,
                    Slot = slot,
                    VertexAtPoint = vp,
                }
            );
            return;
        }

        stats.Count++;
        stats.DifferentSlot |= stats.Slot != slot;
        stats.Seam |= _visual && stats.VertexAtPoint != vp;
        _neighborEdges[other] = stats;
    }

    private CollapseMode ClassifyCollapse(MeshEdge edge)
    {
        EdgeKind kind = InspectEdge(edge, out _, out _);
        if (kind == EdgeKind.NonManifold)
        {
            return CollapseMode.None;
        }

        PointConstraint a = ClassifyPoint(edge.A);
        PointConstraint b = ClassifyPoint(edge.B);
        return kind switch
        {
            EdgeKind.Interior => ChooseMode(a, b, PointConstraint.Interior),
            EdgeKind.Seam => ChooseMode(a, b, PointConstraint.SmoothSeam),
            EdgeKind.MaterialBoundary => ChooseMode(a, b, PointConstraint.SmoothMaterial),
            EdgeKind.OpenBoundary => ChooseMode(a, b, PointConstraint.SmoothOpen),
            _ => CollapseMode.None,
        };
    }

    private static CollapseMode ChooseMode(
        PointConstraint a,
        PointConstraint b,
        PointConstraint smooth
    )
    {
        if (a == smooth && b == smooth)
        {
            return CollapseMode.Free;
        }

        if (a == smooth && b > smooth)
        {
            return CollapseMode.KeepB;
        }

        if (b == smooth && a > smooth)
        {
            return CollapseMode.KeepA;
        }

        return CollapseMode.None;
    }

    private bool TryEdge(Face face, MeshEdge edge, out int a, out int b)
    {
        Rotate(face, edge.A, out a, out int next, out int previous);
        b = _weld[next] == edge.B ? next : previous;
        return _weld[b] == edge.B;
    }

    private bool TryDirectedEdge(
        Face face,
        int keep,
        int drop,
        out int vKeep,
        out int vDrop,
        out int vOpposite
    )
    {
        Rotate(face, keep, out vKeep, out int next, out int previous);
        if (_weld[next] == drop)
        {
            vDrop = next;
            vOpposite = previous;
            return true;
        }

        if (_weld[previous] == drop)
        {
            vDrop = previous;
            vOpposite = next;
            return true;
        }

        vDrop = -1;
        vOpposite = -1;
        return false;
    }

    private void Rotate(Face face, int point, out int vertex, out int next, out int previous)
    {
        if (_weld[face.A] == point)
        {
            (vertex, next, previous) = (face.A, face.B, face.C);
        }
        else if (_weld[face.B] == point)
        {
            (vertex, next, previous) = (face.B, face.C, face.A);
        }
        else
        {
            (vertex, next, previous) = (face.C, face.A, face.B);
        }
    }

    private bool TryPrepare(
        EdgeCandidate candidate,
        int target,
        out Vector3 position,
        out CollapseMode mode
    )
    {
        CollapseMode allowed = ClassifyCollapse(candidate.Edge);
        if (allowed == CollapseMode.None)
        {
            position = default;
            mode = CollapseMode.None;
            return false;
        }

        if (allowed is CollapseMode.KeepA or CollapseMode.KeepB)
        {
            return TryMode(candidate.Edge, allowed, target, out position, out mode);
        }

        if (candidate.T is > 0f and < 1f)
        {
            mode = CollapseMode.Free;
            if (PrepareWith(candidate.Edge, candidate.T, CollapseMode.Free, target, out position))
            {
                return true;
            }
        }

        CollapseMode first = candidate.T <= 0.5f ? CollapseMode.KeepA : CollapseMode.KeepB;
        CollapseMode second = first == CollapseMode.KeepA ? CollapseMode.KeepB : CollapseMode.KeepA;
        if (
            TryMode(candidate.Edge, first, target, out position, out mode)
            || TryMode(candidate.Edge, second, target, out position, out mode)
        )
        {
            return true;
        }

        if (candidate.T is <= 0f or >= 1f)
        {
            mode = CollapseMode.Free;
            return PrepareWith(candidate.Edge, 0.5f, CollapseMode.Free, target, out position);
        }

        return false;
    }

    private bool TryMode(
        MeshEdge edge,
        CollapseMode candidateMode,
        int target,
        out Vector3 position,
        out CollapseMode mode
    )
    {
        mode = candidateMode;
        return PrepareWith(
            edge,
            candidateMode == CollapseMode.KeepA ? 0f : 1f,
            candidateMode,
            target,
            out position
        );
    }

    private bool PrepareWith(
        MeshEdge edge,
        float t,
        CollapseMode mode,
        int target,
        out Vector3 position
    )
    {
        int keep = mode == CollapseMode.KeepB ? edge.B : edge.A;
        int drop = mode == CollapseMode.KeepB ? edge.A : edge.B;
        bool keepFixed = mode is CollapseMode.KeepA or CollapseMode.KeepB;
        Point keepPoint = _points[keep];
        Point dropPoint = _points[drop];
        position = keepFixed
            ? keepPoint.Position
            : Vector3.Lerp(keepPoint.Position, dropPoint.Position, t);
        ResetScratch(keepPoint, dropPoint);
        if (!CollectRemoved(keep, drop, t, keepFixed, target) || !LinkCondition(edge))
        {
            return false;
        }

        return CheckIncidentFaces(keep, drop, keepFixed, position);
    }

    private void ResetScratch(Point keepPoint, Point dropPoint)
    {
        _incident.Clear();
        _incident.UnionWith(keepPoint.Faces);
        _incident.UnionWith(dropPoint.Faces);
        _pairs.Clear();
        _interpolated.Clear();
        _removed.Clear();
        _neighbors.Clear();
        _faceKeys.Clear();
    }

    private bool CollectRemoved(int keep, int drop, float t, bool keepFixed, int target)
    {
        int slot0 = -1;
        int slot0Removed = 0;
        int slot1 = -1;
        int slot1Removed = 0;
        foreach (int id in _points[keep].Faces)
        {
            Face face = _faces[id];
            if (!TryDirectedEdge(face, keep, drop, out int vKeep, out int vDrop, out int vOpposite))
            {
                continue;
            }

            _removed.Add(id);
            _neighbors.Add(_weld[vOpposite]);
            if (slot0 < 0 || slot0 == face.Slot)
            {
                slot0 = face.Slot;
                slot0Removed++;
            }
            else
            {
                slot1 = face.Slot;
                slot1Removed++;
            }

            if (_visual && !Pair(vKeep, vDrop, t, keepFixed))
            {
                return false;
            }
        }

        return _removed.Count is (1 or 2)
            && _neighbors.Count == _removed.Count
            && Count - _removed.Count >= target - 1
            && _slotCounts[slot0] > slot0Removed
            && (slot1 < 0 || _slotCounts[slot1] > slot1Removed);
    }

    private bool CheckIncidentFaces(int keep, int drop, bool keepFixed, Vector3 position)
    {
        HashSet<int> dropFaces = _points[drop].Faces;
        if (keepFixed)
        {
            foreach (int id in _incident)
            {
                if (_removed.Contains(id) || dropFaces.Contains(id))
                {
                    continue;
                }

                Face face = _faces[id];
                _faceKeys.Add(SortedKey(_weld[face.A], _weld[face.B], _weld[face.C]));
            }
        }

        foreach (int id in _incident)
        {
            if (_removed.Contains(id) || (keepFixed && !dropFaces.Contains(id)))
            {
                continue;
            }

            if (!CheckFace(_faces[id], keep, drop, keepFixed, position))
            {
                return false;
            }
        }

        return true;
    }

    private bool LinkCondition(MeshEdge edge)
    {
        var a = _points[edge.A].Faces;
        var b = _points[edge.B].Faces;
        foreach (int id in a)
        {
            Rotate(_faces[id], edge.A, out _, out int next, out int previous);
            if (ExtraCommon(_weld[next], edge, b) || ExtraCommon(_weld[previous], edge, b))
            {
                return false;
            }
        }

        return true;
    }

    private bool ExtraCommon(int point, MeshEdge edge, HashSet<int> faces)
    {
        if (point == edge.B || _neighbors.Contains(point))
        {
            return false;
        }

        foreach (int id in _points[point].Faces)
        {
            if (faces.Contains(id))
            {
                return true;
            }
        }

        return false;
    }

    private bool Pair(int vKeep, int vDrop, float t, bool keepFixed)
    {
        if (_pairs.TryGetValue(vDrop, out int previous))
        {
            return previous == vKeep;
        }

        if (_interpolated.ContainsKey(vKeep))
        {
            return false;
        }

        FigureVertex vk = _vertices[vKeep];
        FigureVertex vd = _vertices[vDrop];
        if (vk.Tangent.W != vd.Tangent.W || Vector3.Dot(vk.Normal, vd.Normal) <= -0.5f)
        {
            return false;
        }

        if (keepFixed)
        {
            _pairs.Add(vDrop, vKeep);
            _interpolated.Add(vKeep, vk);
            return true;
        }

        Vector3 normalSum = Vector3.Lerp(vk.Normal, vd.Normal, t);
        Vector3 normal =
            normalSum.LengthSquared() > 1e-12f
                ? Vector3.Normalize(normalSum)
                : (t <= 0.5f ? vk.Normal : vd.Normal);
        Vector4 packed = Vector4.Lerp(vk.Tangent, vd.Tangent, t);
        var raw = new Vector3(packed.X, packed.Y, packed.Z);
        Vector3 ortho = raw - Vector3.Dot(raw, normal) * normal;
        if (ortho.LengthSquared() <= 1e-12f)
        {
            Vector4 fallback = t <= 0.5f ? vk.Tangent : vd.Tangent;
            raw = new(fallback.X, fallback.Y, fallback.Z);
            ortho = raw - Vector3.Dot(raw, normal) * normal;
        }

        Vector3 tangent = Vector3.Normalize(ortho);
        if (!FigureGeometry.Finite(normal) || !FigureGeometry.Finite(tangent))
        {
            return false;
        }

        _pairs.Add(vDrop, vKeep);
        _interpolated.Add(
            vKeep,
            new(default, normal, new(tangent, vk.Tangent.W), Vector2.Lerp(vk.Uv, vd.Uv, t))
        );
        return true;
    }

    private bool CheckFace(Face face, int keep, int drop, bool keepFixed, Vector3 position)
    {
        int a = _weld[face.A];
        int b = _weld[face.B];
        int c = _weld[face.C];
        Vector3 before = Normal(_points[a].Position, _points[b].Position, _points[c].Position);
        Vector3 after = Normal(
            After(a, keep, drop, position),
            After(b, keep, drop, position),
            After(c, keep, drop, position)
        );
        if (
            !(after.LengthSquared() > 1e-22f)
            || Vector3.Dot(before, after) <= 0f
            || !_faceKeys.Add(
                SortedKey(a == drop ? keep : a, b == drop ? keep : b, c == drop ? keep : c)
            )
        )
        {
            return false;
        }

        return !_visual || CheckUv(face, keep, drop, keepFixed);
    }

    private bool CheckUv(Face face, int keep, int drop, bool keepFixed)
    {
        if (
            !TryUv(face.A, keep, drop, keepFixed, out Vector2 a)
            || !TryUv(face.B, keep, drop, keepFixed, out Vector2 b)
            || !TryUv(face.C, keep, drop, keepFixed, out Vector2 c)
        )
        {
            return false;
        }

        if (face.UvSign == 0)
        {
            return true;
        }

        float after = UvArea(a, b, c);
        return MathF.Abs(after) > 1e-12f && MathF.Sign(after) == face.UvSign;
    }

    private bool TryUv(int vertex, int keep, int drop, bool keepFixed, out Vector2 uv)
    {
        uv = _vertices[vertex].Uv;
        int welded = _weld[vertex];
        if (welded == drop)
        {
            if (!_pairs.TryGetValue(vertex, out vertex))
            {
                return false;
            }

            uv = keepFixed ? _vertices[vertex].Uv : _interpolated[vertex].Uv;
            return true;
        }

        if (welded != keep || keepFixed)
        {
            return true;
        }

        if (!_interpolated.TryGetValue(vertex, out FigureVertex value))
        {
            return false;
        }

        uv = value.Uv;
        return true;
    }

    private static float UvArea(Vector2 a, Vector2 b, Vector2 c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private Vector3 After(int point, int keep, int drop, Vector3 position) =>
        point == keep || point == drop ? position : _points[point].Position;

    private static (int, int, int) SortedKey(int a, int b, int c)
    {
        if (a > b)
            (a, b) = (b, a);
        if (b > c)
            (b, c) = (c, b);
        if (a > b)
            (a, b) = (b, a);
        return (a, b, c);
    }

    private void Collapse(MeshEdge edge, Vector3 position, CollapseMode mode)
    {
        int keep = mode == CollapseMode.KeepB ? edge.B : edge.A;
        int drop = mode == CollapseMode.KeepB ? edge.A : edge.B;
        bool keepFixed = mode is CollapseMode.KeepA or CollapseMode.KeepB;
        foreach (int id in _incident)
        {
            Face face = _faces[id];
            AddEdges(face);
            Detach(id, face);
        }

        if (!keepFixed)
        {
            _points[keep].Position = position;
            foreach ((int id, FigureVertex vertex) in _interpolated)
            {
                _vertices[id] = vertex;
            }
        }

        _points[keep].Error.Merge(_points[drop].Error);
        Rotate(_faces[_removed[0]], keep, out int representative, out _, out _);
        foreach (int id in _incident)
        {
            Face face = _faces[id];
            if (_removed.Contains(id))
            {
                face.Removed = true;
                Count--;
                _slotCounts[face.Slot]--;
            }
            else
            {
                face.A = Remap(face.A, drop, representative);
                face.B = Remap(face.B, drop, representative);
                face.C = Remap(face.C, drop, representative);
                Attach(id, face);
                AddEdges(face);
            }

            _faces[id] = face;
        }

        RefreshEdges();
    }

    private int Remap(int vertex, int drop, int proxy) =>
        _weld[vertex] == drop ? (_visual ? _pairs[vertex] : proxy) : vertex;

    private void AddEdges(Face face)
    {
        int a = _weld[face.A];
        int b = _weld[face.B];
        int c = _weld[face.C];
        _dirtyEdges.Add(MeshEdge.Of(a, b));
        _dirtyEdges.Add(MeshEdge.Of(b, c));
        _dirtyEdges.Add(MeshEdge.Of(c, a));
    }

    private void RefreshEdges()
    {
        foreach (MeshEdge edge in _dirtyEdges)
        {
            _work.Tick();
            CollapseMode mode = ClassifyCollapse(edge);
            if (mode == CollapseMode.None)
            {
                _heap.Remove(edge);
                continue;
            }

            Point a = _points[edge.A];
            Point b = _points[edge.B];
            Quadric q = a.Error;
            q.Merge(b.Error);
            (double error, float t) = mode switch
            {
                CollapseMode.KeepA => (q.Evaluate(a.Position), 0f),
                CollapseMode.KeepB => (q.Evaluate(b.Position), 1f),
                _ => q.Along(a.Position, b.Position),
            };
            _heap.Set(new(edge, error, t, mode));
        }

        _dirtyEdges.Clear();
    }

    internal FigureGeometry Export()
    {
        var indices = new int[Count * 3];
        var slots = new FigureRange[_slotCounts.Length];
        int offset = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int count = _slotCounts[i] * 3;
            slots[i] = new(offset, count, 0, 0, 0);
            offset += count;
        }

        var next = new int[slots.Length];
        for (int i = 0; i < next.Length; i++)
        {
            next[i] = slots[i].Start;
        }

        var vertices = new List<FigureVertex>();
        var mapped = new Dictionary<int, int>();
        foreach (Face face in _faces)
        {
            _work.Tick();
            if (!face.Removed)
            {
                indices[next[face.Slot]++] = ExportVertex(face.A, mapped, vertices);
                indices[next[face.Slot]++] = ExportVertex(face.B, mapped, vertices);
                indices[next[face.Slot]++] = ExportVertex(face.C, mapped, vertices);
            }
        }

        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = new(slots[i].Start, slots[i].Count, 0, 0, vertices.Count);
        }

        return new(vertices.ToArray(), indices, slots);
    }

    private int ExportVertex(int original, Dictionary<int, int> mapped, List<FigureVertex> vertices)
    {
        int key = _visual ? original : _weld[original];
        if (!mapped.TryGetValue(key, out int index))
        {
            index = vertices.Count;
            mapped.Add(key, index);
            FigureVertex vertex = _vertices[original];
            vertices.Add(
                new(
                    _points[_weld[original]].Position * _scale + _origin,
                    vertex.Normal,
                    vertex.Tangent,
                    vertex.Uv
                )
            );
        }

        return index;
    }
}
