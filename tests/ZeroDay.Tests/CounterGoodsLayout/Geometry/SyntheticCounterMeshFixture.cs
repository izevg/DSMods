using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout.Slicing;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.Geometry;

internal static class SyntheticCounterMeshFixture
{
    internal const float GrommetOuterRadius = 0.0293f; // 58.6 mm diameter
    internal const float TabletopMinX = -0.8200f;
    internal const float TabletopMaxX = 0.8200f;
    internal const float TabletopMinY = -0.3300f;
    internal const float TabletopMaxY = 0.3100f;
    internal const float TabletopMinZ = 0.9200f;
    internal const float TabletopMaxZ = 0.9500f;

    internal static readonly (float X, float Y)[] ShippingGrommetCenters =
    [
        (0.750f, -0.120f),
        (-0.085f, 0.030f),
        (-0.631f, -0.014f),
    ];

    internal static MeshSliceData BuildShippingCounterBody(
        bool shareBoundaryVerticesWithCabinet = false,
        bool includeSecondUvChannel = true,
        bool includeTangentsAndColors = true,
        bool subdivideAtMiddleSlicePlane = false
    )
    {
        var mesh = new MeshBuilder(includeSecondUvChannel, includeTangentsAndColors);
        AddTabletopSubmesh(mesh, subdivideAtMiddleSlicePlane);
        AddCabinetSubmesh(mesh, shareBoundaryVerticesWithCabinet);
        AddPosterSubmeshes(mesh);
        mesh.AddAxisBox(4, -0.45f, -0.05f, 0.05f, 0.28f, 0.72f, 0.88f, true, true);
        return mesh.Build();
    }

    internal static MeshSliceData BuildMeshWithSubMicronBevelEdges(int microBevelCount = 6)
    {
        var mesh = new MeshBuilder(includeSecondUvChannel: true, includeTangentsAndColors: true);
        AddTabletopSubmesh(mesh, subdivideAtMiddleSlicePlane: false);
        const float microStep = 0.000000865f; // 0.865 µm matching shipping mesh 1757 micro bevels
        for (int i = 0; i < microBevelCount; i++)
        {
            float yBase = -0.320f + i * 0.002f;
            float zBase = TabletopMaxZ - 0.001f - i * 0.001f;
            mesh.AddBevelStrip(
                0,
                TabletopMinX,
                TabletopMaxX,
                yBase,
                yBase + microStep,
                zBase,
                zBase + microStep
            );
        }

        AddCabinetSubmesh(mesh, shareBoundaryVerticesWithCabinet: false);
        AddPosterSubmeshes(mesh);
        mesh.AddAxisBox(4, -0.45f, -0.05f, 0.05f, 0.28f, 0.72f, 0.88f, true, true);
        return mesh.Build();
    }

    internal static MeshSliceData BuildMeshWithGrommetOnSlicePlane(float sliceX)
    {
        var mesh = new MeshBuilder(includeSecondUvChannel: true, includeTangentsAndColors: true);
        AddTabletopSubmesh(mesh, subdivideAtMiddleSlicePlane: false);
        mesh.AddGrommetRing(0, sliceX, 0f, TabletopMaxZ + 0.0017f, GrommetOuterRadius, 16);
        AddCabinetSubmesh(mesh, shareBoundaryVerticesWithCabinet: false);
        AddPosterSubmeshes(mesh);
        mesh.AddAxisBox(4, -0.45f, -0.05f, 0.05f, 0.28f, 0.72f, 0.88f, true, true);
        return mesh.Build();
    }

    private static void AddTabletopSubmesh(MeshBuilder mesh, bool subdivideAtMiddleSlicePlane)
    {
        if (subdivideAtMiddleSlicePlane)
        {
            mesh.AddAxisBox(
                0,
                TabletopMinX,
                -0.380f,
                TabletopMinY,
                TabletopMaxY,
                TabletopMinZ,
                TabletopMaxZ,
                includeRightCap: false,
                includeLeftCap: true
            );
            mesh.AddAxisBox(
                0,
                -0.380f,
                TabletopMaxX,
                TabletopMinY,
                TabletopMaxY,
                TabletopMinZ,
                TabletopMaxZ,
                includeRightCap: true,
                includeLeftCap: false
            );
        }
        else
        {
            mesh.AddAxisBox(
                0,
                TabletopMinX,
                TabletopMaxX,
                TabletopMinY,
                TabletopMaxY,
                TabletopMinZ,
                TabletopMaxZ,
                includeRightCap: true,
                includeLeftCap: true
            );
        }

        foreach ((float gx, float gy) in ShippingGrommetCenters)
        {
            mesh.AddGrommetRing(0, gx, gy, TabletopMaxZ + 0.0017f, GrommetOuterRadius, 24);
        }
    }

    private static void AddCabinetSubmesh(MeshBuilder mesh, bool shareBoundaryVerticesWithCabinet)
    {
        if (shareBoundaryVerticesWithCabinet)
        {
            mesh.AddSharedCabinetTriangle();
        }

        mesh.AddAxisBox(1, -0.80f, 0.80f, -0.30f, 0.29f, 0.00f, 0.92f, true, true);
    }

    private static void AddPosterSubmeshes(MeshBuilder mesh)
    {
        mesh.AddPosterQuad(2, 0.19f, 0.61f, -0.305f, 0.185f, 0.779f);
        mesh.AddPosterQuad(3, -0.61f, -0.19f, -0.305f, 0.185f, 0.779f);
    }

    private sealed class MeshBuilder
    {
        private readonly List<Vector3> _positions = [];
        private readonly List<Vector3> _normals = [];
        private readonly List<Vector4>? _tangents;
        private readonly List<Vector4>? _colors;
        private readonly List<Vector4> _uv0 = [];
        private readonly List<Vector4>? _uv1;
        private readonly List<int>[] _submeshes =
        [
            [],
            [],
            [],
            [],
            [],
        ];

        internal MeshBuilder(bool includeSecondUvChannel, bool includeTangentsAndColors)
        {
            _tangents = includeTangentsAndColors ? [] : null;
            _colors = includeTangentsAndColors ? [] : null;
            _uv1 = includeSecondUvChannel ? [] : null;
        }

        internal void AddSharedCabinetTriangle()
        {
            int sharedA = _submeshes[0][0];
            int sharedB = _submeshes[0][1];
            int corner = AddVertex(
                new Vector3(0f, -0.30f, 0.40f),
                -Vector3.UnitY,
                new Vector4(1f, 0f, 0f, 1f),
                new Vector4(0.8f, 0.7f, 0.6f, 1f),
                new Vector2(0.5f, 0.5f)
            );
            _submeshes[1].Add(sharedA);
            _submeshes[1].Add(sharedB);
            _submeshes[1].Add(corner);
        }

        internal void AddAxisBox(
            int submesh,
            float x0,
            float x1,
            float y0,
            float y1,
            float z0,
            float z1,
            bool includeRightCap,
            bool includeLeftCap
        )
        {
            AddBoxHorizontalFaces(submesh, x0, x1, y0, y1, z0, z1);
            AddBoxSideFaces(submesh, x0, x1, y0, y1, z0, z1, includeRightCap, includeLeftCap);
        }

        private void AddBoxHorizontalFaces(
            int submesh,
            float x0,
            float x1,
            float y0,
            float y1,
            float z0,
            float z1
        )
        {
            AddQuad(
                submesh,
                new Vector3(x0, y0, z1),
                new Vector3(x1, y0, z1),
                new Vector3(x1, y1, z1),
                new Vector3(x0, y1, z1),
                Vector3.UnitZ,
                new Vector4(1f, 0f, 0f, 1f),
                new Vector2(MapU(x0), MapV(y0)),
                new Vector2(MapU(x1), MapV(y0)),
                new Vector2(MapU(x1), MapV(y1)),
                new Vector2(MapU(x0), MapV(y1))
            );
            AddQuad(
                submesh,
                new Vector3(x0, y1, z0),
                new Vector3(x1, y1, z0),
                new Vector3(x1, y0, z0),
                new Vector3(x0, y0, z0),
                -Vector3.UnitZ,
                new Vector4(1f, 0f, 0f, -1f),
                new Vector2(MapU(x0), MapV(y1)),
                new Vector2(MapU(x1), MapV(y1)),
                new Vector2(MapU(x1), MapV(y0)),
                new Vector2(MapU(x0), MapV(y0))
            );
        }

        private void AddBoxSideFaces(
            int submesh,
            float x0,
            float x1,
            float y0,
            float y1,
            float z0,
            float z1,
            bool includeRightCap,
            bool includeLeftCap
        )
        {
            AddQuad(
                submesh,
                new Vector3(x0, y0, z0),
                new Vector3(x1, y0, z0),
                new Vector3(x1, y0, z1),
                new Vector3(x0, y0, z1),
                -Vector3.UnitY,
                new Vector4(1f, 0f, 0f, 1f),
                new Vector2(MapU(x0), 0.12f),
                new Vector2(MapU(x1), 0.12f),
                new Vector2(MapU(x1), 0.18f),
                new Vector2(MapU(x0), 0.18f)
            );
            AddQuad(
                submesh,
                new Vector3(x1, y1, z0),
                new Vector3(x0, y1, z0),
                new Vector3(x0, y1, z1),
                new Vector3(x1, y1, z1),
                Vector3.UnitY,
                new Vector4(-1f, 0f, 0f, 1f),
                new Vector2(MapU(x1), 0.82f),
                new Vector2(MapU(x0), 0.82f),
                new Vector2(MapU(x0), 0.88f),
                new Vector2(MapU(x1), 0.88f)
            );
            if (includeLeftCap)
            {
                AddQuad(
                    submesh,
                    new Vector3(x0, y1, z0),
                    new Vector3(x0, y0, z0),
                    new Vector3(x0, y0, z1),
                    new Vector3(x0, y1, z1),
                    -Vector3.UnitX,
                    new Vector4(0f, -1f, 0f, 1f),
                    new Vector2(0.10f, 0.12f),
                    new Vector2(0.14f, 0.12f),
                    new Vector2(0.14f, 0.18f),
                    new Vector2(0.10f, 0.18f)
                );
            }

            if (includeRightCap)
            {
                AddQuad(
                    submesh,
                    new Vector3(x1, y0, z0),
                    new Vector3(x1, y1, z0),
                    new Vector3(x1, y1, z1),
                    new Vector3(x1, y0, z1),
                    Vector3.UnitX,
                    new Vector4(0f, 1f, 0f, 1f),
                    new Vector2(0.86f, 0.12f),
                    new Vector2(0.90f, 0.12f),
                    new Vector2(0.90f, 0.18f),
                    new Vector2(0.86f, 0.18f)
                );
            }
        }

        internal void AddBevelStrip(
            int submesh,
            float x0,
            float x1,
            float y0,
            float y1,
            float z0,
            float z1
        )
        {
            Vector3 normal = Vector3.Normalize(new Vector3(0f, -1f, 1f));
            AddQuad(
                submesh,
                new Vector3(x0, y0, z0),
                new Vector3(x1, y0, z0),
                new Vector3(x1, y1, z1),
                new Vector3(x0, y1, z1),
                normal,
                new Vector4(1f, 0f, 0f, 1f),
                new Vector2(MapU(x0), 0.11f),
                new Vector2(MapU(x1), 0.11f),
                new Vector2(MapU(x1), 0.115f),
                new Vector2(MapU(x0), 0.115f)
            );
        }

        internal void AddPosterQuad(int submesh, float x0, float x1, float y, float z0, float z1) =>
            AddQuad(
                submesh,
                new Vector3(x0, y, z0),
                new Vector3(x1, y, z0),
                new Vector3(x1, y, z1),
                new Vector3(x0, y, z1),
                -Vector3.UnitY,
                new Vector4(1f, 0f, 0f, 1f),
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            );

        internal void AddGrommetRing(
            int submesh,
            float cx,
            float cy,
            float z,
            float radius,
            int segments
        )
        {
            var dark = new Vector4(0.2f, 0.2f, 0.2f, 1f);
            int center = AddVertex(
                new Vector3(cx, cy, z),
                Vector3.UnitZ,
                new Vector4(1f, 0f, 0f, 1f),
                dark,
                new Vector2(0.5f, 0.5f)
            );
            int ringStart = _positions.Count;
            for (int i = 0; i < segments; i++)
            {
                double angle = 2.0 * Math.PI * i / segments;
                float dx = (float)Math.Cos(angle) * radius;
                float dy = (float)Math.Sin(angle) * radius;
                AddVertex(
                    new Vector3(cx + dx, cy + dy, z),
                    Vector3.UnitZ,
                    new Vector4(1f, 0f, 0f, 1f),
                    dark,
                    new Vector2(0.5f + dx * 2f, 0.5f + dy * 2f)
                );
            }

            List<int> tris = _submeshes[submesh];
            for (int i = 0; i < segments; i++)
            {
                tris.Add(center);
                tris.Add(ringStart + i);
                tris.Add(ringStart + (i + 1) % segments);
            }
        }

        internal MeshSliceData Build()
        {
            MeshUvChannel[] channels = _uv1 is not null
                ? [new MeshUvChannel(0, 2, _uv0.ToArray()), new MeshUvChannel(1, 2, _uv1.ToArray())]
                : [new MeshUvChannel(0, 2, _uv0.ToArray())];
            return new MeshSliceData(
                _positions.ToArray(),
                _normals.ToArray(),
                _tangents?.ToArray(),
                _colors?.ToArray(),
                channels,
                [
                    _submeshes[0].ToArray(),
                    _submeshes[1].ToArray(),
                    _submeshes[2].ToArray(),
                    _submeshes[3].ToArray(),
                    _submeshes[4].ToArray(),
                ]
            );
        }

        private void AddQuad(
            int submesh,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            Vector3 normal,
            Vector4 tangent,
            Vector2 u0,
            Vector2 u1,
            Vector2 u2,
            Vector2 u3
        )
        {
            var white = Vector4.One;
            int i0 = AddVertex(p0, normal, tangent, white, u0);
            int i1 = AddVertex(p1, normal, tangent, white, u1);
            int i2 = AddVertex(p2, normal, tangent, white, u2);
            int i3 = AddVertex(p3, normal, tangent, white, u3);
            List<int> tris = _submeshes[submesh];
            tris.Add(i0);
            tris.Add(i1);
            tris.Add(i2);
            tris.Add(i0);
            tris.Add(i2);
            tris.Add(i3);
        }

        private int AddVertex(
            Vector3 position,
            Vector3 normal,
            Vector4 tangent,
            Vector4 color,
            Vector2 uv
        )
        {
            int index = _positions.Count;
            _positions.Add(position);
            _normals.Add(normal);
            _tangents?.Add(tangent);
            _colors?.Add(color);
            _uv0.Add(new Vector4(uv.X, uv.Y, 0f, 0f));
            _uv1?.Add(new Vector4(uv.X * 0.5f, uv.Y * 0.5f, 0f, 0f));
            return index;
        }

        private static float MapU(float x) =>
            0.10f + ((x - TabletopMinX) / (TabletopMaxX - TabletopMinX)) * 0.80f;

        private static float MapV(float y) =>
            0.10f + ((y - TabletopMinY) / (TabletopMaxY - TabletopMinY)) * 0.80f;
    }
}
