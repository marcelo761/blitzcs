using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsMeshEditsTests
{
    [Fact]
    public void FitMesh_nonuniform_scales_translates_transforms_normals_and_supports_negative_extents()
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateMesh();
            var surface1 = LegacyGraphics.CreateSurface(mesh);
            var surface2 = LegacyGraphics.CreateSurface(mesh);
            LegacyGraphics.AddVertex(surface1, 1, 2, 3, .1f, .2f);
            LegacyGraphics.AddVertex(surface1, 3, 2, 3, .3f, .4f);
            LegacyGraphics.AddVertex(surface2, 1, 6, 3, .5f, .6f);
            LegacyGraphics.AddVertex(surface2, 1, 2, 11, .7f, .8f);
            LegacyGraphics.VertexNormal(surface1, 0, 1, 2, 3);
            LegacyGraphics.VertexTexCoords(surface1, 0, .7f, .8f, coordSet: 1);

            LegacyGraphics.FitMesh(mesh, -5, 10, 0, 4, 12, 32);

            Assert.Equal(4, LegacyGraphics.MeshWidth(mesh), 4);
            Assert.Equal(12, LegacyGraphics.MeshHeight(mesh), 4);
            Assert.Equal(32, LegacyGraphics.MeshDepth(mesh), 4);
            AssertVector(new Vector3(-5, 10, 0), LegacyGraphics.GetVertexForTesting(surface1, 0).Position);
            AssertVector(new Vector3(-1, 10, 0), LegacyGraphics.GetVertexForTesting(surface1, 1).Position);
            AssertVector(new Vector3(-5, 22, 0), LegacyGraphics.GetVertexForTesting(surface2, 0).Position);
            AssertVector(new Vector3(-5, 10, 32), LegacyGraphics.GetVertexForTesting(surface2, 1).Position);
            AssertVector(new Vector3(12, 16, 18), LegacyGraphics.GetVertexForTesting(surface1, 0).Normal);
            Assert.Equal(new Vector2(.1f, .2f), LegacyGraphics.GetVertexForTesting(surface1, 0).TexCoord);
            Assert.Equal(new Vector2(.7f, .8f), LegacyGraphics.GetVertexForTesting(surface1, 0).TexCoord2);

            // Negative target extents define the same axis-aligned box without mirroring normals.
            LegacyGraphics.FitMesh(mesh, 10, 20, 30, -2, -6, -8);

            Assert.Equal(2, LegacyGraphics.MeshWidth(mesh), 4);
            Assert.Equal(6, LegacyGraphics.MeshHeight(mesh), 4);
            Assert.Equal(8, LegacyGraphics.MeshDepth(mesh), 4);
            AssertVector(new Vector3(8, 14, 22), LegacyGraphics.GetVertexForTesting(surface1, 0).Position);
            AssertVector(new Vector3(10, 14, 22), LegacyGraphics.GetVertexForTesting(surface1, 1).Position);
            AssertVector(new Vector3(8, 20, 22), LegacyGraphics.GetVertexForTesting(surface2, 0).Position);
            AssertVector(new Vector3(8, 14, 30), LegacyGraphics.GetVertexForTesting(surface2, 1).Position);
            AssertVector(new Vector3(1.5f, 2, 4.5f), LegacyGraphics.GetVertexForTesting(surface1, 0).Normal);
        });
    }

    [Fact]
    public void FitMesh_uniform_preserves_aspect_ratio_centers_in_box_and_handles_zero_extent_axis()
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateMesh();
            var surface = LegacyGraphics.CreateSurface(mesh);
            LegacyGraphics.AddVertex(surface, 1, 2, 3);
            LegacyGraphics.AddVertex(surface, 3, 2, 3);
            LegacyGraphics.AddVertex(surface, 1, 6, 3);
            LegacyGraphics.AddVertex(surface, 1, 2, 11);
            LegacyGraphics.VertexNormal(surface, 0, 1, 2, 3);

            LegacyGraphics.FitMesh(mesh, 0, 0, 0, 10, 12, 16, uniform: 1);

            Assert.Equal(4, LegacyGraphics.MeshWidth(mesh), 4);
            Assert.Equal(8, LegacyGraphics.MeshHeight(mesh), 4);
            Assert.Equal(16, LegacyGraphics.MeshDepth(mesh), 4);
            AssertVector(new Vector3(3, 2, 0), LegacyGraphics.GetVertexForTesting(surface, 0).Position);
            AssertVector(new Vector3(7, 2, 0), LegacyGraphics.GetVertexForTesting(surface, 1).Position);
            AssertVector(new Vector3(3, 10, 0), LegacyGraphics.GetVertexForTesting(surface, 2).Position);
            AssertVector(new Vector3(3, 2, 16), LegacyGraphics.GetVertexForTesting(surface, 3).Position);
            AssertVector(new Vector3(4, 8, 12), LegacyGraphics.GetVertexForTesting(surface, 0).Normal);

            // Planar geometry has zero Z extent; uniform and nonuniform fits must stay finite.
            var flatMesh = LegacyGraphics.CreateMesh();
            var flatSurface = LegacyGraphics.CreateSurface(flatMesh);
            LegacyGraphics.AddVertex(flatSurface, 0, 0, 5);
            LegacyGraphics.AddVertex(flatSurface, 2, 0, 5);
            LegacyGraphics.AddVertex(flatSurface, 0, 1, 5);
            LegacyGraphics.VertexNormal(flatSurface, 0, 0, 0, 1);

            LegacyGraphics.FitMesh(flatMesh, 0, 0, 10, 10, 10, 10, uniform: 1);

            Assert.Equal(10, LegacyGraphics.MeshWidth(flatMesh), 4);
            Assert.Equal(5, LegacyGraphics.MeshHeight(flatMesh), 4);
            Assert.Equal(0, LegacyGraphics.MeshDepth(flatMesh), 4);
            AssertVector(new Vector3(0, 2.5f, 15), LegacyGraphics.GetVertexForTesting(flatSurface, 0).Position);
            AssertVector(new Vector3(10, 2.5f, 15), LegacyGraphics.GetVertexForTesting(flatSurface, 1).Position);
            AssertVector(new Vector3(0, 7.5f, 15), LegacyGraphics.GetVertexForTesting(flatSurface, 2).Position);
            AssertVector(new Vector3(0, 0, 25), LegacyGraphics.GetVertexForTesting(flatSurface, 0).Normal);

            LegacyGraphics.FitMesh(flatMesh, 0, 0, 0, 5, 20, 8, uniform: 0);

            Assert.Equal(5, LegacyGraphics.MeshWidth(flatMesh), 4);
            Assert.Equal(20, LegacyGraphics.MeshHeight(flatMesh), 4);
            Assert.Equal(0, LegacyGraphics.MeshDepth(flatMesh), 4);
            AssertVector(new Vector3(0, 0, 4), LegacyGraphics.GetVertexForTesting(flatSurface, 0).Position);
            AssertVector(new Vector3(5, 0, 4), LegacyGraphics.GetVertexForTesting(flatSurface, 1).Position);
            AssertVector(new Vector3(0, 20, 4), LegacyGraphics.GetVertexForTesting(flatSurface, 2).Position);
            AssertVector(new Vector3(0, 0, 50), LegacyGraphics.GetVertexForTesting(flatSurface, 0).Normal);
        });
    }

    [Fact]
    public void FitMesh_and_PaintMesh_handle_empty_geometry_single_vertex_and_invalid_handles()
    {
        WithCleanState(() =>
        {
            var brush = LegacyGraphics.CreateBrush(10, 20, 30);
            var noSurfaceMesh = LegacyGraphics.CreateMesh();
            LegacyGraphics.FitMesh(noSurfaceMesh, 0, 0, 0, 5, 5, 5);
            LegacyGraphics.FitMesh(noSurfaceMesh, 0, 0, 0, 5, 5, 5, uniform: 1);
            LegacyGraphics.PaintMesh(noSurfaceMesh, brush);
            Assert.Equal(0, LegacyGraphics.CountSurfaces(noSurfaceMesh));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.PaintMesh(noSurfaceMesh, 0));

            var emptySurfaceMesh = LegacyGraphics.CreateMesh();
            var emptySurface = LegacyGraphics.CreateSurface(emptySurfaceMesh);
            LegacyGraphics.FitMesh(emptySurfaceMesh, 0, 0, 0, 5, 5, 5);
            LegacyGraphics.FitMesh(emptySurfaceMesh, 0, 0, 0, 5, 5, 5, uniform: 1);
            Assert.Equal(0, LegacyGraphics.CountVertices(emptySurface));

            var pointMesh = LegacyGraphics.CreateMesh();
            var pointSurface = LegacyGraphics.CreateSurface(pointMesh);
            LegacyGraphics.AddVertex(pointSurface, 1, 2, 3);
            LegacyGraphics.VertexNormal(pointSurface, 0, 0, 1, 0);

            LegacyGraphics.FitMesh(pointMesh, 10, 20, 30, 4, 6, 8, uniform: 1);
            AssertVector(new Vector3(12, 23, 34), LegacyGraphics.GetVertexForTesting(pointSurface, 0).Position);
            AssertVector(new Vector3(0, 1, 0), LegacyGraphics.GetVertexForTesting(pointSurface, 0).Normal);

            LegacyGraphics.FitMesh(pointMesh, 0, 0, 0, 2, 4, 6, uniform: 0);
            AssertVector(new Vector3(1, 2, 3), LegacyGraphics.GetVertexForTesting(pointSurface, 0).Position);
            AssertVector(new Vector3(0, 1, 0), LegacyGraphics.GetVertexForTesting(pointSurface, 0).Normal);

            Assert.Throws<ArgumentException>(() => LegacyGraphics.FitMesh(0, 0, 0, 0, 1, 1, 1));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.PaintMesh(0, brush));
            LegacyGraphics.FreeBrush(brush);
            Assert.Throws<ArgumentException>(() => LegacyGraphics.PaintMesh(emptySurfaceMesh, brush));
        });
    }

    [Fact]
    public void PaintMesh_paints_all_surfaces_independently_and_manages_brush_and_texture_lifetime()
    {
        WithCleanState(() =>
        {
            var mesh = LegacyGraphics.CreateMesh();
            var surfaceA = LegacyGraphics.CreateSurface(mesh);
            var surfaceB = LegacyGraphics.CreateSurface(mesh);

            var entityBrush = LegacyGraphics.CreateBrush(128, 255, 64);
            LegacyGraphics.BrushAlpha(entityBrush, 0.8f);
            LegacyGraphics.PaintEntity(mesh, entityBrush);
            LegacyGraphics.FreeBrush(entityBrush);

            var texture = new LegacyGraphics.TextureRep(910_401, 4, 4, 1, [new LegacyGraphics.TextureFrame(null!, 910_402)]);
            LegacyGraphics.RegisterTextureForTesting(texture);
            var sourceBrush = LegacyGraphics.CreateBrush(64, 128, 255);
            try
            {
                LegacyGraphics.BrushAlpha(sourceBrush, 0.5f);
                LegacyGraphics.BrushShininess(sourceBrush, 0.25f);
                LegacyGraphics.BrushBlend(sourceBrush, 3);
                LegacyGraphics.BrushFX(sourceBrush, 2);
                LegacyGraphics.BrushTexture(sourceBrush, texture.Handle);
            }
            finally
            {
                // Detach the null GPU stub frame so disposal tests refcounting without dereferencing a D3D11Texture.
                texture.Frames.Clear();
            }

            Assert.Equal(1, texture.BindingReferences);

            LegacyGraphics.PaintMesh(mesh, sourceBrush);
            Assert.Equal(3, texture.BindingReferences);

            var expectedColor = new Vector4(64 / 255f, 128 / 255f, 1, 0.5f);
            var snapA = LegacyGraphics.GetSurfaceBrush(surfaceA);
            var snapB = LegacyGraphics.GetSurfaceBrush(surfaceB);
            Assert.Equal(expectedColor, LegacyGraphics.GetBrushColorForTesting(snapA));
            Assert.Equal(expectedColor, LegacyGraphics.GetBrushColorForTesting(snapB));
            Assert.Equal((3, 2, 0.25f), LegacyGraphics.GetBrushSettingsForTesting(snapA));
            Assert.Equal((3, 2, 0.25f), LegacyGraphics.GetBrushSettingsForTesting(snapB));
            LegacyGraphics.FreeBrush(snapA);
            LegacyGraphics.FreeBrush(snapB);
            Assert.Equal(3, texture.BindingReferences);

            // Entity-level material stays independent of PaintMesh.
            Assert.Equal(new Vector4(128 / 255f, 1, 64 / 255f, 0.8f),
                LegacyGraphics.GetEntityMaterialColorForTesting(mesh));

            // Mutating and freeing the source brush must not alter or invalidate painted surfaces.
            LegacyGraphics.BrushColor(sourceBrush, 0, 0, 0);
            LegacyGraphics.BrushAlpha(sourceBrush, 0.1f);
            LegacyGraphics.BrushShininess(sourceBrush, 0.9f);
            LegacyGraphics.FreeTexture(texture.Handle);
            LegacyGraphics.FreeBrush(sourceBrush);

            Assert.Equal(0, texture.CallerHandles);
            Assert.Equal(2, texture.BindingReferences);
            Assert.False(texture.Disposed);
            Assert.Equal(expectedColor, LegacyGraphics.GetSurfaceMaterialColorForTesting(surfaceA));
            Assert.Equal(expectedColor, LegacyGraphics.GetSurfaceMaterialColorForTesting(surfaceB));
            Assert.Equal(0.25f, LegacyGraphics.GetSurfaceMaterialShininessForTesting(surfaceA));
            Assert.Equal(0.25f, LegacyGraphics.GetSurfaceMaterialShininessForTesting(surfaceB));

            // Surfaces own independent material copies; replacing one releases only its binding.
            var replacement = LegacyGraphics.CreateBrush(10, 20, 30);
            LegacyGraphics.PaintSurface(surfaceA, replacement);
            Assert.Equal(new Vector4(10 / 255f, 20 / 255f, 30 / 255f, 1),
                LegacyGraphics.GetSurfaceMaterialColorForTesting(surfaceA));
            Assert.Equal(expectedColor, LegacyGraphics.GetSurfaceMaterialColorForTesting(surfaceB));
            Assert.Equal(1, texture.BindingReferences);
            Assert.False(texture.Disposed);

            // Repainting the mesh disposes the remaining previous surface material and frees the texture.
            LegacyGraphics.PaintMesh(mesh, replacement);
            Assert.Equal(0, texture.BindingReferences);
            Assert.True(texture.Disposed);
            Assert.Equal(new Vector4(10 / 255f, 20 / 255f, 30 / 255f, 1),
                LegacyGraphics.GetSurfaceMaterialColorForTesting(surfaceB));

            LegacyGraphics.FreeBrush(replacement);
            Assert.Throws<ArgumentException>(() => LegacyGraphics.PaintMesh(mesh, replacement));
        });
    }

    private static void AssertVector(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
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
