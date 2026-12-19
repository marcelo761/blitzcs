using System.Numerics;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

/// <summary>TerrainGrid against terrainrep.cpp: ROAM refinement, error tree and collision triangles.</summary>
public sealed class TerrainRefinementTests
{
    // Six planes around the whole terrain, so nothing is culled.
    private static Plane[] Around(int size) =>
    [
        new(Vector3.UnitX, 1), new(-Vector3.UnitX, size + 1),
        new(Vector3.UnitY, 1), new(-Vector3.UnitY, 2),
        new(Vector3.UnitZ, 1), new(-Vector3.UnitZ, size + 1),
    ];

    private static TerrainGrid Bumpy(int size, int seed = 3)
    {
        var random = new Random(seed);
        var terrain = new TerrainGrid(size);
        for (var z = 0; z < size; z++)
            for (var x = 0; x < size; x++)
                terrain.SetHeight(x, z, random.Next(256) / 255f, false);
        return terrain;
    }

    [Fact]
    public void A_flat_terrain_renders_and_collides_as_its_two_base_triangles()
    {
        var terrain = new TerrainGrid(64);
        var vertices = new List<TerrainVertex>();
        var indices = new List<uint>();
        terrain.Render(Around(64), new Vector3(32, 1, 32), vertices, indices);
        Assert.Equal(4, vertices.Count);
        Assert.Equal(new uint[] { 1, 0, 2, 3, 2, 0 }, indices);
        Assert.Equal(2, terrain.CollisionTriangles().Length);
    }

    [Fact]
    public void Collision_uses_every_full_resolution_triangle_of_a_rough_terrain()
    {
        const int size = 16;
        var terrain = Bumpy(size);
        var triangles = terrain.CollisionTriangles();
        Assert.Equal(size * size * 2, triangles.Length);
        var area = 0f;
        foreach (var triangle in triangles)
        {
            Assert.Equal(TerrainGrid.CollisionTriangleIndex, triangle.Index);
            foreach (var corner in new[] { triangle.A, triangle.B, triangle.C })
            {
                Assert.Equal(corner.X, MathF.Round(corner.X));
                Assert.Equal(terrain.Height((int)corner.X & (size - 1), (int)corner.Z & (size - 1)), corner.Y);
            }
            // Wound like the rendered triangles (v0, v2, v1): the normal faces up.
            var normal = Vector3.Cross(new Vector3(triangle.B.X - triangle.A.X, 0, triangle.B.Z - triangle.A.Z),
                new Vector3(triangle.C.X - triangle.A.X, 0, triangle.C.Z - triangle.A.Z));
            Assert.True(normal.Y > 0, "every triangle keeps the base triangles' winding");
            area += MathF.Abs(normal.Y) / 2;
        }
        Assert.Equal(size * size, area);
    }

    [Fact]
    public void The_detail_level_bounds_the_refinement_and_the_eye_draws_it_closer()
    {
        var terrain = Bumpy(64);
        var vertices = new List<TerrainVertex>();
        var indices = new List<uint>();
        var counts = new List<int>();
        foreach (var detail in new[] { 0, 100, 1000, 4000 })
        {
            terrain.SetDetail(detail, false);
            terrain.Render(Around(64), new Vector3(8, 2, 8), vertices, indices);
            counts.Add(indices.Count / 3);
            foreach (var vertex in vertices)
                Assert.Equal(terrain.Height((int)vertex.Position.X & 63, (int)vertex.Position.Z & 63), vertex.Position.Y);
        }
        Assert.Equal(2, counts[0]);
        Assert.True(counts[1] < counts[2] && counts[2] < counts[3], string.Join(",", counts));
        // The splits stop once the budget of output triangles is spent: at most one forced split pair beyond it.
        Assert.InRange(counts[2], 900, 1000 + 64);

        // Triangles near the eye are smaller than the ones far from it.
        terrain.SetDetail(1000, false);
        terrain.Render(Around(64), new Vector3(8, 2, 8), vertices, indices);
        float near = 0, far = 0;
        int nearCount = 0, farCount = 0;
        for (var i = 0; i < indices.Count; i += 3)
        {
            Vector3 a = vertices[(int)indices[i]].Position, b = vertices[(int)indices[i + 1]].Position, c = vertices[(int)indices[i + 2]].Position;
            var area = MathF.Abs(Vector3.Cross(b - a with { Y = 0 }, c - a with { Y = 0 }).Y) / 2;
            var centre = (a + b + c) / 3;
            var distance = Vector2.Distance(new Vector2(centre.X, centre.Z), new Vector2(8, 8));
            if (distance < 12) { near += area; nearCount++; }
            else if (distance > 40) { far += area; farCount++; }
        }
        Assert.True(near / nearCount < far / farCount, $"near {near / nearCount}, far {far / farCount}");
    }

    [Fact]
    public void Triangles_outside_the_frustum_are_culled()
    {
        var terrain = Bumpy(32);
        var vertices = new List<TerrainVertex>();
        var indices = new List<uint>();
        var planes = Around(32);
        planes[0] = new Plane(Vector3.UnitX, -100); // x >= 100: beyond the terrain
        terrain.Render(planes, new Vector3(16, 2, 16), vertices, indices);
        // Culled triangles still count toward out_cnt, so the four corners are written with no triangle.
        Assert.Equal(4, vertices.Count);
        Assert.Empty(indices);

        planes[0] = new Plane(Vector3.UnitX, -16); // x >= 16: only half of it
        terrain.Render(planes, new Vector3(24, 2, 16), vertices, indices);
        Assert.NotEmpty(indices);
        for (var i = 0; i < indices.Count; i += 3)
        {
            var right = MathF.Max(vertices[(int)indices[i]].Position.X,
                MathF.Max(vertices[(int)indices[i + 1]].Position.X, vertices[(int)indices[i + 2]].Position.X));
            Assert.True(right >= 16, "every drawn triangle reaches the visible half");
        }
    }

    [Fact]
    public void Morphing_moves_the_newest_vertices_toward_their_parents()
    {
        var terrain = Bumpy(64);
        var vertices = new List<TerrainVertex>();
        var indices = new List<uint>();
        terrain.SetDetail(500, true);
        terrain.Render(Around(64), new Vector3(8, 2, 8), vertices, indices);
        var moved = vertices.Count(v => v.Position.Y != terrain.Height((int)v.Position.X & 63, (int)v.Position.Z & 63));
        Assert.True(moved > 0);
        // The four corners and the oldest vertices keep their heights.
        for (var i = 0; i < 4; i++)
            Assert.Equal(terrain.Height((int)vertices[i].Position.X & 63, (int)vertices[i].Position.Z & 63), vertices[i].Position.Y);
    }

    [Fact]
    public void Realtime_changes_keep_the_same_error_tree_as_a_full_rebuild()
    {
        var incremental = Bumpy(32);
        incremental.CollisionTriangles();
        var rebuilt = Bumpy(32);
        // Away from the edges: a realtime change at x or z 0/size updates only the triangles at that coordinate,
        // not those at its wrapped copy, exactly as calcErr( id,x,z,... ) does.
        foreach (var (x, z, h) in new[] { (3, 4, 0f), (16, 16, 1f), (30, 5, .5f), (7, 29, .25f), (1, 17, .75f) })
        {
            incremental.SetHeight(x, z, h, true);
            rebuilt.SetHeight(x, z, h, false);
        }
        Assert.Equal(rebuilt.CollisionTriangles(), incremental.CollisionTriangles());
        var a = (new List<TerrainVertex>(), new List<uint>());
        var b = (new List<TerrainVertex>(), new List<uint>());
        incremental.Render(Around(32), new Vector3(5, 1, 9), a.Item1, a.Item2);
        rebuilt.Render(Around(32), new Vector3(5, 1, 9), b.Item1, b.Item2);
        Assert.Equal(b.Item1, a.Item1);
        Assert.Equal(b.Item2, a.Item2);
    }

    [Fact]
    public void Heights_are_stored_with_the_truncating_byte_conversion()
    {
        var terrain = new TerrainGrid(4);
        terrain.SetHeight(1, 1, 1.5f, false);   // 382 -> 126
        terrain.SetHeight(2, 1, -.5f, false);   // -127 -> 129
        terrain.SetHeight(3, 1, .9999f, false); // 254.97 -> 254
        terrain.SetHeight(5, 1, 1, false);      // outside 0..size: ignored
        Assert.Equal(126 / 255f, terrain.Height(1, 1));
        Assert.Equal(129 / 255f, terrain.Height(2, 1));
        Assert.Equal(254 / 255f, terrain.Height(3, 1));
        Assert.Equal(0, terrain.Height(1, 2));
        for (var value = 0; value < 256; value++)
        {
            terrain.SetHeight(0, 0, value / 255f, false);
            Assert.Equal(value / 255f, terrain.Height(0, 0));
        }
    }

    [Fact]
    public void Shading_gives_the_original_averaged_face_normals()
    {
        var terrain = new TerrainGrid(8);
        terrain.SetHeight(4, 4, 1, false);
        terrain.SetShading(true);
        terrain.SetDetail(10000, false);
        var vertices = new List<TerrainVertex>();
        var indices = new List<uint>();
        terrain.Render(Around(8), new Vector3(4, 2, 4), vertices, indices);
        var peak = vertices.Single(v => v.Position == new Vector3(4, 1, 4));
        Assert.Equal(Vector3.UnitY, peak.Normal);
        var side = vertices.First(v => v.Position == new Vector3(5, 0, 4));
        Assert.True(side.Normal.X > 0 && side.Normal.Y > 0, side.Normal.ToString());
        Assert.Equal(1, side.Normal.Length(), 5);
    }
}
