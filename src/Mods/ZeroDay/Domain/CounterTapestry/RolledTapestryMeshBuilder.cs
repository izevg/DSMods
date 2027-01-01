using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ModsBase.Domain.Resources;
using static DojinshiShop.ZeroDay.Domain.CounterTapestry.RolledTapestrySpec;

namespace DojinshiShop.ZeroDay.Domain.CounterTapestry;

public static class RolledTapestryMeshBuilder
{
    public static MeshGeometryData Build((int U0, int V0, int U1, int V1) frontUv)
    {
        var geometry = new Geometry();
        var cloth = new List<int>();
        var trim = new List<int>();
        var min = new Vector2(frontUv.U0, frontUv.V0) / UvScale;
        var max = new Vector2(frontUv.U1, frontUv.V1) / UvScale;

        geometry.AddSide(ClothRadiusMeters, 0f, ClothLengthMeters, cloth, min, max);
        geometry.AddDisc(ClothRadiusMeters, 0f, false, trim);
        geometry.AddDisc(ClothRadiusMeters, ClothLengthMeters, true, trim);

        geometry.AddSide(
            RodRadiusMeters,
            -RodProtrusionMeters,
            0f,
            trim,
            Vector2.Zero,
            Vector2.One
        );
        geometry.AddDisc(RodRadiusMeters, -RodProtrusionMeters, false, trim);
        geometry.AddSide(
            RodRadiusMeters,
            ClothLengthMeters,
            ClothLengthMeters + RodProtrusionMeters,
            trim,
            Vector2.Zero,
            Vector2.One
        );
        geometry.AddDisc(RodRadiusMeters, ClothLengthMeters + RodProtrusionMeters, true, trim);

        return new MeshGeometryData(
            geometry.Positions.ToArray(),
            geometry.Normals.ToArray(),
            geometry.Uvs.ToArray(),
            cloth.ToArray(),
            trim.ToArray(),
            (
                new Vector3(
                    -RolledTapestrySpec.ClothRadiusMeters,
                    -RolledTapestrySpec.RodProtrusionMeters,
                    -RolledTapestrySpec.DiameterMeters
                ),
                new Vector3(
                    RolledTapestrySpec.ClothRadiusMeters,
                    RolledTapestrySpec.ClothLengthMeters + RolledTapestrySpec.RodProtrusionMeters,
                    0f
                )
            )
        );
    }

    private static Vector3 Radial(int index)
    {
        // Duplicate the seam underneath the scroll, where the cloth meets the counter.
        double angle = (index % Segments) * (2 * Math.PI / Segments);
        return new Vector3((float)Math.Sin(angle), 0f, (float)Math.Cos(angle));
    }

    private sealed class Geometry
    {
        internal List<Vector3> Positions { get; } = new();
        internal List<Vector3> Normals { get; } = new();
        internal List<Vector2> Uvs { get; } = new();

        internal void AddSide(
            float radius,
            float low,
            float high,
            List<int> triangles,
            Vector2 minUv,
            Vector2 maxUv
        )
        {
            int start = Positions.Count;
            for (int index = 0; index <= Segments; index++)
            {
                Vector3 radial = Radial(index);
                // The angle sweeps toward the viewer's left on the outside of the roll.
                float u =
                    index == Segments
                        ? minUv.X
                        : maxUv.X - (maxUv.X - minUv.X) * ((float)index / Segments);

                AddVertex(low, radius, radial, radial, new Vector2(u, minUv.Y));
                AddVertex(high, radius, radial, radial, new Vector2(u, maxUv.Y));
            }

            for (int index = 0; index < Segments; index++)
            {
                int bottom = start + 2 * index;
                triangles.Add(bottom);
                triangles.Add(bottom + 2);
                triangles.Add(bottom + 1);
                triangles.Add(bottom + 2);
                triangles.Add(bottom + 3);
                triangles.Add(bottom + 1);
            }
        }

        internal void AddDisc(float radius, float y, bool top, List<int> triangles)
        {
            int center = Positions.Count;
            Vector3 normal = top ? Vector3.UnitY : -Vector3.UnitY;
            var uvCenter = new Vector2(0.5f, 0.5f);
            AddVertex(y, 0f, Vector3.Zero, normal, uvCenter);

            for (int index = 0; index < Segments; index++)
            {
                Vector3 radial = Radial(index);
                AddVertex(
                    y,
                    radius,
                    radial,
                    normal,
                    uvCenter + 0.5f * new Vector2(radial.X, radial.Z)
                );
                int current = center + 1 + index;
                int next = center + 1 + (index + 1) % Segments;
                triangles.Add(center);
                triangles.Add(top ? current : next);
                triangles.Add(top ? next : current);
            }
        }

        private void AddVertex(float y, float radius, Vector3 radial, Vector3 normal, Vector2 uv)
        {
            Positions.Add(new Vector3(0f, y, -ClothRadiusMeters) + radial * radius);
            Normals.Add(normal);
            Uvs.Add(uv);
        }
    }
}
