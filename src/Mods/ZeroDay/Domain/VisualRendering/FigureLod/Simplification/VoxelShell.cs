using System;
using System.Collections.Generic;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.FigureLod;

internal static class VoxelShell
{
    private const int Side = 64;
    private const int Slice = Side * Side;
    private const int Volume = Slice * Side;
    private static readonly int[] s_offsets =
    [
        0,
        1,
        Side,
        Side + 1,
        Slice,
        Slice + 1,
        Slice + Side,
        Slice + Side + 1,
    ];
    private static readonly int[] s_tetrahedra =
    [
        0,
        1,
        3,
        7,
        0,
        3,
        2,
        7,
        0,
        2,
        6,
        7,
        0,
        6,
        4,
        7,
        0,
        4,
        5,
        7,
        0,
        5,
        1,
        7,
    ];

    internal static FigureGeometry? Build(FigureGeometry source, FigureWork work)
    {
        Vector3 min = source.Vertices[0].Position;
        Vector3 max = min;
        foreach (FigureVertex vertex in source.Vertices)
        {
            work.Tick();
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }

        Vector3 size = max - min;
        float cell = MathF.Max(size.X, MathF.Max(size.Y, size.Z)) / (Side - 5);
        if (!float.IsFinite(cell) || cell <= 0f)
        {
            return null;
        }

        Vector3 origin = min - new Vector3(2 * cell);
        var grid = new byte[Volume];
        for (int i = 0; i < source.Indices.Length; i += 3)
        {
            work.Tick();
            Vector3 a = (source.Vertices[source.Indices[i]].Position - origin) / cell;
            Vector3 b = (source.Vertices[source.Indices[i + 1]].Position - origin) / cell;
            Vector3 c = (source.Vertices[source.Indices[i + 2]].Position - origin) / cell;
            MarkTriangle(grid, a, b, c, work);
        }

        FillExterior(grid, work);
        return Extract(grid, origin, cell, work);
    }

    private static void MarkTriangle(byte[] grid, Vector3 a, Vector3 b, Vector3 c, FigureWork work)
    {
        Vector3 min = Vector3.Min(a, Vector3.Min(b, c)) - new Vector3(0.5001f);
        Vector3 max = Vector3.Max(a, Vector3.Max(b, c)) + new Vector3(0.5001f);
        Span<Vector3> axes = stackalloc Vector3[10];
        Vector3 ab = b - a;
        Vector3 bc = c - b;
        Vector3 ca = a - c;
        axes[0] = Vector3.Cross(ab, bc);
        BoxAxes(ab, axes.Slice(1, 3));
        BoxAxes(bc, axes.Slice(4, 3));
        BoxAxes(ca, axes.Slice(7, 3));
        for (
            int z = Math.Max(1, (int)MathF.Ceiling(min.Z));
            z <= Math.Min(Side - 2, (int)max.Z);
            z++
        )
        {
            for (
                int y = Math.Max(1, (int)MathF.Ceiling(min.Y));
                y <= Math.Min(Side - 2, (int)max.Y);
                y++
            )
            {
                for (
                    int x = Math.Max(1, (int)MathF.Ceiling(min.X));
                    x <= Math.Min(Side - 2, (int)max.X);
                    x++
                )
                {
                    work.Tick();
                    int cell = z * Slice + y * Side + x;
                    var center = new Vector3(x, y, z);
                    if (grid[cell] == 0 && Covers(axes, a - center, b - center, c - center))
                    {
                        grid[cell] = 1;
                    }
                }
            }
        }
    }

    private static void BoxAxes(Vector3 edge, Span<Vector3> axes)
    {
        axes[0] = Vector3.Cross(edge, Vector3.UnitX);
        axes[1] = Vector3.Cross(edge, Vector3.UnitY);
        axes[2] = Vector3.Cross(edge, Vector3.UnitZ);
    }

    private static bool Covers(ReadOnlySpan<Vector3> axes, Vector3 a, Vector3 b, Vector3 c)
    {
        foreach (Vector3 axis in axes)
        {
            Vector3 abs = Vector3.Abs(axis);
            float extent = 0.5001f * (abs.X + abs.Y + abs.Z);
            float pa = Vector3.Dot(axis, a);
            float pb = Vector3.Dot(axis, b);
            float pc = Vector3.Dot(axis, c);
            if (
                MathF.Min(pa, MathF.Min(pb, pc)) > extent
                || MathF.Max(pa, MathF.Max(pb, pc)) < -extent
            )
            {
                return false;
            }
        }

        return true;
    }

    private static void FillExterior(byte[] grid, FigureWork work)
    {
        var queue = new Queue<int>();
        Visit(grid, queue, 0);
        while (queue.Count > 0)
        {
            work.Tick();
            int i = queue.Dequeue();
            int x = i % Side;
            int y = i / Side % Side;
            if (x > 0)
                Visit(grid, queue, i - 1);
            if (x < Side - 1)
                Visit(grid, queue, i + 1);
            if (y > 0)
                Visit(grid, queue, i - Side);
            if (y < Side - 1)
                Visit(grid, queue, i + Side);
            if (i >= Slice)
                Visit(grid, queue, i - Slice);
            if (i < Volume - Slice)
                Visit(grid, queue, i + Slice);
        }
    }

    private static void Visit(byte[] grid, Queue<int> queue, int i)
    {
        if (grid[i] == 0)
        {
            grid[i] = 2;
            queue.Enqueue(i);
        }
    }

    private static FigureGeometry? Extract(byte[] grid, Vector3 origin, float cell, FigureWork work)
    {
        var triangles = new List<int>();
        var vertices = new List<FigureVertex>();
        var writer = new ShellWriter(origin, cell, triangles, vertices);
        for (int z = 0; z < Side - 1; z++)
        {
            for (int y = 0; y < Side - 1; y++)
            {
                for (int x = 0; x < Side - 1; x++)
                {
                    work.Tick();
                    int i = z * Slice + y * Side + x;
                    int filled = 0;
                    foreach (int corner in s_offsets)
                    {
                        filled += grid[i + corner] == 2 ? 0 : 1;
                    }

                    if (filled is > 0 and < 8)
                    {
                        EmitCube(grid, i, writer);
                        if (
                            416L * (triangles.Count / 3) + 352L * vertices.Count
                            > FigureLodPolicy.WorkLimit
                        )
                        {
                            return null;
                        }
                    }
                }
            }
        }

        return new(
            vertices.ToArray(),
            triangles.ToArray(),
            [new(0, triangles.Count, 0, 0, vertices.Count)]
        );
    }

    private static void EmitCube(byte[] grid, int cube, ShellWriter writer)
    {
        Span<int> solid = stackalloc int[4];
        Span<int> empty = stackalloc int[4];
        for (int tet = 0; tet < s_tetrahedra.Length; tet += 4)
        {
            int filled = 0;
            int outside = 0;
            for (int j = 0; j < 4; j++)
            {
                int corner = cube + s_offsets[s_tetrahedra[tet + j]];
                if (grid[corner] == 2)
                {
                    empty[outside++] = corner;
                }
                else
                {
                    solid[filled++] = corner;
                }
            }

            if (filled is 0 or 4)
            {
                continue;
            }

            Vector3 direction = GridPoint(empty[0]) - GridPoint(solid[0]);
            if (filled == 2)
            {
                int a = writer.Edge(solid[0], empty[0]);
                int b = writer.Edge(solid[0], empty[1]);
                int c = writer.Edge(solid[1], empty[1]);
                int d = writer.Edge(solid[1], empty[0]);
                writer.Emit(a, b, c, direction);
                writer.Emit(a, c, d, direction);
            }
            else if (filled == 1)
            {
                writer.Emit(
                    writer.Edge(solid[0], empty[0]),
                    writer.Edge(solid[0], empty[1]),
                    writer.Edge(solid[0], empty[2]),
                    direction
                );
            }
            else
            {
                writer.Emit(
                    writer.Edge(solid[0], empty[0]),
                    writer.Edge(solid[1], empty[0]),
                    writer.Edge(solid[2], empty[0]),
                    direction
                );
            }
        }
    }

    private sealed class ShellWriter(
        Vector3 origin,
        float scale,
        List<int> triangles,
        List<FigureVertex> vertices
    )
    {
        private readonly Dictionary<MeshEdge, int> _edges = [];

        internal int Edge(int a, int b)
        {
            MeshEdge edge = MeshEdge.Of(a, b);
            if (!_edges.TryGetValue(edge, out int index))
            {
                index = vertices.Count;
                _edges.Add(edge, index);
                vertices.Add(
                    new(
                        origin + (GridPoint(a) + GridPoint(b)) * (scale * 0.5f),
                        default,
                        default,
                        default
                    )
                );
            }

            return index;
        }

        internal void Emit(int a, int b, int c, Vector3 direction)
        {
            Vector3 va = vertices[a].Position;
            Vector3 normal = Vector3.Cross(vertices[b].Position - va, vertices[c].Position - va);
            triangles.Add(a);
            if (Vector3.Dot(normal, direction) >= 0f)
            {
                triangles.Add(b);
                triangles.Add(c);
            }
            else
            {
                triangles.Add(c);
                triangles.Add(b);
            }
        }
    }

    private static Vector3 GridPoint(int index) =>
        new(index % Side, index / Side % Side, index / Slice);
}
