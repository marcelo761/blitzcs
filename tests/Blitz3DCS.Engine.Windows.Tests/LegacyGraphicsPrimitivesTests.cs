using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Blitz3DCS.Graphics.D3D11;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsPrimitivesTests
{
    [Fact]
    public void Primitive_command_signatures_and_defaults_match_blitz3d_profile()
    {
        var sphere = typeof(LegacyGraphics).GetMethod(nameof(LegacyGraphics.CreateSphere))!;
        Assert.Equal(typeof(int), sphere.ReturnType);
        var sphereParams = sphere.GetParameters();
        Assert.Equal(2, sphereParams.Length);
        Assert.Equal("segments", sphereParams[0].Name);
        Assert.Equal(typeof(int), sphereParams[0].ParameterType);
        Assert.Equal(8, sphereParams[0].DefaultValue);
        Assert.Equal("parent", sphereParams[1].Name);
        Assert.Equal(typeof(int), sphereParams[1].ParameterType);
        Assert.Equal(0, sphereParams[1].DefaultValue);

        var cylinder = typeof(LegacyGraphics).GetMethod(nameof(LegacyGraphics.CreateCylinder))!;
        Assert.Equal(typeof(int), cylinder.ReturnType);
        var cylinderParams = cylinder.GetParameters();
        Assert.Equal(3, cylinderParams.Length);
        Assert.Equal("segments", cylinderParams[0].Name);
        Assert.Equal(typeof(int), cylinderParams[0].ParameterType);
        Assert.Equal(8, cylinderParams[0].DefaultValue);
        Assert.Equal("solid", cylinderParams[1].Name);
        Assert.Equal(typeof(int), cylinderParams[1].ParameterType);
        Assert.Equal(1, cylinderParams[1].DefaultValue);
        Assert.Equal("parent", cylinderParams[2].Name);
        Assert.Equal(typeof(int), cylinderParams[2].ParameterType);
        Assert.Equal(0, cylinderParams[2].DefaultValue);

        var cone = typeof(LegacyGraphics).GetMethod(nameof(LegacyGraphics.CreateCone))!;
        Assert.Equal(typeof(int), cone.ReturnType);
        var coneParams = cone.GetParameters();
        Assert.Equal(3, coneParams.Length);
        Assert.Equal("segments", coneParams[0].Name);
        Assert.Equal(typeof(int), coneParams[0].ParameterType);
        Assert.Equal(8, coneParams[0].DefaultValue);
        Assert.Equal("solid", coneParams[1].Name);
        Assert.Equal(typeof(int), coneParams[1].ParameterType);
        Assert.Equal(1, coneParams[1].DefaultValue);
        Assert.Equal("parent", coneParams[2].Name);
        Assert.Equal(typeof(int), coneParams[2].ParameterType);
        Assert.Equal(0, coneParams[2].DefaultValue);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    public void Sphere_has_unit_bounds_outward_normals_uv_seams_and_cube_matching_winding(int segments)
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateSphere(segments);
            Assert.True(mesh > 0);
            Assert.Equal(1, LegacyGraphics.CountSurfaces(mesh));

            var surface = LegacyGraphics.GetSurface(mesh, 1);
            var hSegs = segments * 2;
            var ringStride = hSegs + 1;
            var ringCount = segments - 1;
            var expectedVertices = 2 * hSegs + ringCount * ringStride;
            var expectedTriangles = 2 * hSegs * ringCount;

            Assert.Equal(expectedVertices, LegacyGraphics.CountVertices(surface));
            Assert.Equal(expectedTriangles, LegacyGraphics.CountTriangles(surface));
            Assert.Equal(2f, LegacyGraphics.MeshHeight(mesh), 4);
            if (segments % 2 == 0)
            {
                Assert.Equal(2f, LegacyGraphics.MeshWidth(mesh), 4);
                Assert.Equal(2f, LegacyGraphics.MeshDepth(mesh), 4);
            }

            var (vertices, indices) = ReadSurfaceGeometry(surface);
            AssertOutwardGeometry(vertices, indices, expectUnitSphere: true);

            for (var ring = 0; ring < ringCount; ring++)
            {
                var start = hSegs + ring * ringStride;
                var end = start + hSegs;
                AssertUvSeamPair(vertices[start], vertices[end]);
            }
        });
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(8, 1)]
    [InlineData(8, 2)]
    [InlineData(3, 0)]
    [InlineData(8, 0)]
    public void Cylinder_supports_optional_caps_hard_cap_normals_uv_seam_and_outward_winding(int segments, int solid)
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateCylinder(segments, solid);
            Assert.True(mesh > 0);
            var capped = solid != 0;
            Assert.Equal(capped ? 2 : 1, LegacyGraphics.CountSurfaces(mesh));

            var sideSurface = LegacyGraphics.GetSurface(mesh, 1);
            var ringStride = segments + 1;
            Assert.Equal(2 * ringStride, LegacyGraphics.CountVertices(sideSurface));
            Assert.Equal(2 * segments, LegacyGraphics.CountTriangles(sideSurface));
            Assert.Equal(2f, LegacyGraphics.MeshHeight(mesh), 4);
            if (segments % 4 == 0)
            {
                Assert.Equal(2f, LegacyGraphics.MeshWidth(mesh), 4);
                Assert.Equal(2f, LegacyGraphics.MeshDepth(mesh), 4);
            }

            var (sideVertices, sideIndices) = ReadSurfaceGeometry(sideSurface);
            AssertOutwardGeometry(sideVertices, sideIndices);

            // Side wall top and bottom UV seams share exact 3D positions and radial normals (interleaved pairs).
            AssertUvSeamPair(sideVertices[0], sideVertices[2 * segments]);
            AssertUvSeamPair(sideVertices[1], sideVertices[2 * segments + 1]);
            for (var i = 0; i < sideVertices.Length; i++)
            {
                Assert.Equal(0f, sideVertices[i].Normal.Y, 5);
                Assert.Equal(1f, new Vector2(sideVertices[i].Position.X, sideVertices[i].Position.Z).Length(), 4);
            }

            if (capped)
            {
                var capSurface = LegacyGraphics.GetSurface(mesh, 2);
                Assert.Equal(2 * segments, LegacyGraphics.CountVertices(capSurface));
                Assert.Equal(2 * (segments - 2), LegacyGraphics.CountTriangles(capSurface));
                var (capVertices, capIndices) = ReadSurfaceGeometry(capSurface);
                AssertOutwardGeometry(capVertices, capIndices);
                Assert.Equal(segments, capVertices.Count(v => Vector3.Distance(v.Normal, Vector3.UnitY) < 1e-4f));
                Assert.Equal(segments, capVertices.Count(v => Vector3.Distance(v.Normal, -Vector3.UnitY) < 1e-4f));
                for (var k = 0; k < segments; k++)
                {
                    Assert.Equal(1f, capVertices[k * 2].Position.Y, 5);
                    Assert.Equal(-1f, capVertices[k * 2 + 1].Position.Y, 5);
                }
            }
        });
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(8, 1)]
    [InlineData(8, -1)]
    [InlineData(3, 0)]
    [InlineData(8, 0)]
    public void Cone_supports_optional_base_cap_blitz3d_normals_uv_seam_and_outward_winding(int segments, int solid)
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateCone(segments, solid);
            Assert.True(mesh > 0);
            var capped = solid != 0;
            Assert.Equal(capped ? 2 : 1, LegacyGraphics.CountSurfaces(mesh));

            var sideSurface = LegacyGraphics.GetSurface(mesh, 1);
            Assert.Equal(2 * segments + 1, LegacyGraphics.CountVertices(sideSurface));
            Assert.Equal(segments, LegacyGraphics.CountTriangles(sideSurface));
            Assert.Equal(2f, LegacyGraphics.MeshHeight(mesh), 4);
            if (segments % 4 == 0)
            {
                Assert.Equal(2f, LegacyGraphics.MeshWidth(mesh), 4);
                Assert.Equal(2f, LegacyGraphics.MeshDepth(mesh), 4);
            }

            var (sideVertices, sideIndices) = ReadSurfaceGeometry(sideSurface);
            AssertOutwardGeometry(sideVertices, sideIndices);

            // Blitz3D V1.118 sets apex normals to (0, 1, 0) and base rim normals to pure radial (x, 0, z).
            for (var i = 0; i < segments; i++)
            {
                Assert.Equal(Vector3.UnitY, sideVertices[i].Position);
                Assert.Equal(Vector3.UnitY, sideVertices[i].Normal);
                Assert.Equal((i + 0.5f) / segments, sideVertices[i].TexCoord.X, 5);
                Assert.Equal(0f, sideVertices[i].TexCoord.Y, 5);
            }

            var baseStart = segments;
            AssertUvSeamPair(sideVertices[baseStart], sideVertices[baseStart + segments]);
            for (var i = baseStart; i <= baseStart + segments; i++)
            {
                Assert.Equal(-1f, sideVertices[i].Position.Y, 5);
                Assert.Equal(1f, new Vector2(sideVertices[i].Position.X, sideVertices[i].Position.Z).Length(), 4);
                Assert.Equal(0f, sideVertices[i].Normal.Y, 5);
                Assert.Equal(1f, sideVertices[i].TexCoord.Y, 5);
            }

            if (capped)
            {
                var capSurface = LegacyGraphics.GetSurface(mesh, 2);
                Assert.Equal(segments, LegacyGraphics.CountVertices(capSurface));
                Assert.Equal(segments - 2, LegacyGraphics.CountTriangles(capSurface));
                var (capVertices, capIndices) = ReadSurfaceGeometry(capSurface);
                // Blitz3D V1.118 preserves the base rim's radial normals (x, 0, z) on the cone bottom cap.
                Assert.All(capVertices, v =>
                {
                    Assert.Equal(-1f, v.Position.Y, 5);
                    Assert.Equal(0f, v.Normal.Y, 5);
                });
                for (var i = 0; i < capIndices.Length; i += 3)
                {
                    var a = capVertices[capIndices[i]].Position;
                    var b = capVertices[capIndices[i + 1]].Position;
                    var c = capVertices[capIndices[i + 2]].Position;
                    var faceNormal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                    Assert.True(Vector3.Dot(faceNormal, -Vector3.UnitY) > 0.99f);
                }
            }
        });
    }

    [Fact]
    public void Winding_matches_cube_and_line_pick_respects_front_faces_and_optional_caps()
    {
        var (cubeVertices, cubeIndices) = LegacyGraphics.BuildCubeGeometry();
        AssertOutwardGeometry(cubeVertices, cubeIndices, expectWhiteColor: false, expectMatchingSecondUv: false);

        WithCleanState(() =>
        {
            var sphere = LegacyGraphics.CreateSphere();
            LegacyScene.EntityPickMode(sphere, 2);
            Assert.Equal(sphere, LegacyGraphics.LinePick(0.15f, 0.15f, -5f, 0f, 0f, 10f));
            Assert.True(LegacyScene.PickedZ() < 0f);
            Assert.True(LegacyScene.PickedNZ() < 0f);
            Assert.Equal(sphere, LegacyGraphics.LinePick(0.1f, 5f, 0.2f, 0f, -10f, 0f));
            Assert.True(LegacyScene.PickedY() > 0f);
            Assert.True(LegacyScene.PickedNY() > 0f);
            LegacyGraphics.FreeEntity(sphere);

            var solidCylinder = LegacyGraphics.CreateCylinder(8, solid: 1);
            LegacyScene.EntityPickMode(solidCylinder, 2);
            Assert.Equal(solidCylinder, LegacyGraphics.LinePick(0.2f, 5f, 0.1f, 0f, -10f, 0f));
            Assert.Equal(1f, LegacyScene.PickedY(), 4);
            Assert.Equal(1f, LegacyScene.PickedNY(), 4);
            Assert.Equal(solidCylinder, LegacyGraphics.LinePick(0.2f, -5f, 0.1f, 0f, 10f, 0f));
            Assert.Equal(-1f, LegacyScene.PickedY(), 4);
            Assert.Equal(-1f, LegacyScene.PickedNY(), 4);
            LegacyGraphics.FreeEntity(solidCylinder);

            var hollowCylinder = LegacyGraphics.CreateCylinder(8, solid: 0);
            LegacyScene.EntityPickMode(hollowCylinder, 2);
            Assert.Equal(0, LegacyGraphics.LinePick(0.2f, 5f, 0.1f, 0f, -10f, 0f));
            Assert.Equal(hollowCylinder, LegacyGraphics.LinePick(0.2f, 0f, -5f, 0f, 0f, 10f));
            Assert.True(LegacyScene.PickedNZ() < 0f);
            LegacyGraphics.FreeEntity(hollowCylinder);

            var solidCone = LegacyGraphics.CreateCone(8, solid: 1);
            LegacyScene.EntityPickMode(solidCone, 2);
            Assert.Equal(solidCone, LegacyGraphics.LinePick(0.2f, -5f, 0.1f, 0f, 10f, 0f));
            Assert.Equal(-1f, LegacyScene.PickedY(), 4);
            Assert.Equal(-1f, LegacyScene.PickedNY(), 4);
            Assert.Equal(solidCone, LegacyGraphics.LinePick(0.15f, 0f, -5f, 0f, 0f, 10f));
            Assert.True(LegacyScene.PickedNY() > 0f);
            Assert.True(LegacyScene.PickedNZ() < 0f);
            LegacyGraphics.FreeEntity(solidCone);

            var hollowCone = LegacyGraphics.CreateCone(8, solid: 0);
            LegacyScene.EntityPickMode(hollowCone, 2);
            Assert.Equal(0, LegacyGraphics.LinePick(0.2f, -5f, 0.1f, 0f, 10f, 0f));
            Assert.Equal(hollowCone, LegacyGraphics.LinePick(0.15f, 0f, -5f, 0f, 0f, 10f));
            Assert.True(LegacyScene.PickedNY() > 0f);
            Assert.True(LegacyScene.PickedNZ() < 0f);
        });
    }

    [Fact]
    public void Primitives_attach_to_parent_and_reject_invalid_segments_without_leaking_entities()
    {
        WithCleanState(() =>
        {
            var parent = LegacyScene.CreatePivot();
            LegacyScene.PositionEntity(parent, 3f, 4f, 5f);

            var sphere = LegacyGraphics.CreateSphere(parent: parent);
            var cylinder = LegacyGraphics.CreateCylinder(parent: parent);
            var cone = LegacyGraphics.CreateCone(parent: parent);

            Assert.Equal(parent, LegacyScene.GetParent(sphere));
            Assert.Equal(parent, LegacyScene.GetParent(cylinder));
            Assert.Equal(parent, LegacyScene.GetParent(cone));
            Assert.Equal(3, LegacyScene.CountChildren(parent));
            Assert.Equal((3f, 4f, 5f), (LegacyScene.EntityX(sphere, 1), LegacyScene.EntityY(sphere, 1), LegacyScene.EntityZ(sphere, 1)));

            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateSphere(1, parent));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateSphere(101, parent));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateCylinder(2, 1, parent));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateCylinder(101, 1, parent));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateCone(2, 1, parent));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CreateCone(101, 1, parent));
            Assert.Equal(3, LegacyScene.CountChildren(parent));
        });
    }

    private static (D3D11Vertex[] Vertices, uint[] Indices) ReadSurfaceGeometry(int surface)
    {
        var vertexCount = LegacyGraphics.CountVertices(surface);
        var triangleCount = LegacyGraphics.CountTriangles(surface);
        var vertices = new D3D11Vertex[vertexCount];
        for (var i = 0; i < vertexCount; i++)
            vertices[i] = LegacyGraphics.GetVertexForTesting(surface, i);

        var indices = new uint[triangleCount * 3];
        for (var t = 0; t < triangleCount; t++)
        {
            indices[t * 3] = (uint)LegacyGraphics.TriangleVertex(surface, t, 0);
            indices[t * 3 + 1] = (uint)LegacyGraphics.TriangleVertex(surface, t, 1);
            indices[t * 3 + 2] = (uint)LegacyGraphics.TriangleVertex(surface, t, 2);
        }

        return (vertices, indices);
    }

    private static void AssertUvSeamPair(D3D11Vertex start, D3D11Vertex end)
    {
        Assert.Equal(start.Position, end.Position);
        Assert.Equal(start.Normal, end.Normal);
        Assert.Equal(0f, start.TexCoord.X, 5);
        Assert.Equal(1f, end.TexCoord.X, 5);
        Assert.Equal(start.TexCoord.Y, end.TexCoord.Y, 5);
    }

    private static void AssertOutwardGeometry(
        D3D11Vertex[] vertices,
        uint[] indices,
        bool expectUnitSphere = false,
        bool expectWhiteColor = true,
        bool expectMatchingSecondUv = true)
    {
        Assert.True(vertices.Length > 0);
        Assert.True(indices.Length > 0);
        Assert.Equal(0, indices.Length % 3);

        foreach (var vertex in vertices)
        {
            Assert.True(float.IsFinite(vertex.Position.X) && float.IsFinite(vertex.Position.Y) && float.IsFinite(vertex.Position.Z));
            Assert.Equal(1f, vertex.Normal.Length(), 4);
            Assert.InRange(vertex.TexCoord.X, 0f, 1f);
            Assert.InRange(vertex.TexCoord.Y, 0f, 1f);
            if (expectWhiteColor) Assert.Equal(Vector4.One, vertex.Color);
            if (expectMatchingSecondUv) Assert.Equal(vertex.TexCoord, vertex.TexCoord2);
            if (expectUnitSphere)
            {
                Assert.Equal(1f, vertex.Position.Length(), 4);
                Assert.True(Vector3.Distance(vertex.Normal, vertex.Position) < 1e-4f);
            }
        }

        for (var i = 0; i < indices.Length; i += 3)
        {
            Assert.InRange(indices[i], 0u, (uint)(vertices.Length - 1));
            Assert.InRange(indices[i + 1], 0u, (uint)(vertices.Length - 1));
            Assert.InRange(indices[i + 2], 0u, (uint)(vertices.Length - 1));

            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            Assert.True(cross.Length() > 1e-5f, $"Triangle {i / 3} is degenerate.");

            var faceNormal = Vector3.Normalize(cross);
            var averageNormal = Vector3.Normalize(a.Normal + b.Normal + c.Normal);
            Assert.True(Vector3.Dot(faceNormal, averageNormal) > 0.5f,
                $"Triangle {i / 3} winding disagrees with vertex normals.");
        }
    }

    private static void WithCleanState(Action action)
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try { action(); }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }
}
