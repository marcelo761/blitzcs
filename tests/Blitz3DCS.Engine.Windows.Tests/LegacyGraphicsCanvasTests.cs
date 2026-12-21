using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

/// <summary>Origin, Viewport, Cls, Graphics3D modes and driver switches against bbgraphics.cpp and gxcanvas.cpp.</summary>
public sealed class LegacyGraphicsCanvasTests
{
    [CanvasSmokeFact]
    public void Viewport_is_clipped_to_the_buffer_and_an_outside_rectangle_is_empty()
    {
        WithDisplay(() =>
        {
            LegacyGraphics.Viewport(-4, 2, 10, 100);
            Assert.Equal((0, 2, 6, 30, 0, 0), LegacyGraphics.GetCanvasStateForTesting());
            LegacyGraphics.Viewport(40, 40, 5, 5);
            Assert.Equal((0, 0, 0, 0, 0, 0), LegacyGraphics.GetCanvasStateForTesting());
            LegacyGraphics.Origin(3, -2);
            Assert.Equal((0, 0, 0, 0, 3, -2), LegacyGraphics.GetCanvasStateForTesting());
        });
    }

    [CanvasSmokeFact]
    public void Origin_and_viewport_belong_to_each_buffer_and_reset_with_the_display()
    {
        WithDisplay(() =>
        {
            var texture = LegacyGraphics.CreateTexture(16, 16);
            LegacyGraphics.Origin(5, 6);
            LegacyGraphics.SetBuffer(LegacyGraphics.TextureBuffer(texture));
            Assert.Equal((0, 0, 16, 16, 0, 0), LegacyGraphics.GetCanvasStateForTesting());
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            Assert.Equal((0, 0, 32, 32, 5, 6), LegacyGraphics.GetCanvasStateForTesting());
            LegacyGraphics.FreeTexture(texture);
            LegacyGraphics.Graphics3D(32, 32, 0, 2);
            Assert.Equal((0, 0, 32, 32, 0, 0), LegacyGraphics.GetCanvasStateForTesting());
        });
    }

    [CanvasSmokeFact]
    public void Driver_switches_and_capabilities_follow_the_original_scene()
    {
        WithDisplay(() =>
        {
            Assert.Equal(8, LegacyGraphics.HWTexUnits());
            LegacyGraphics.HWMultiTex(0);
            Assert.Equal(1, LegacyGraphics.HWTexUnits());
            LegacyGraphics.HWMultiTex(1);
            Assert.Equal(8, LegacyGraphics.HWTexUnits());
            Assert.Equal(110, LegacyGraphics.GfxDriverCaps3D());
            LegacyGraphics.Dither(1);
            Assert.True(LegacyGraphics.DitherForTesting);
            LegacyGraphics.WBuffer(1);
            Assert.Equal(0, LegacyGraphics.GraphicsLost());
            LegacyGraphics.BufferDirty(LegacyGraphics.BackBuffer());
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.Stats3D(10));
            Assert.Equal(0f, LegacyGraphics.Stats3D(5));

            // A new display recreates the scene state.
            LegacyGraphics.HWMultiTex(0);
            LegacyGraphics.Graphics3D(32, 32, 0, 2);
            Assert.Equal(8, LegacyGraphics.HWTexUnits());
            Assert.False(LegacyGraphics.DitherForTesting);
        });
    }

    [CanvasSmokeFact]
    public void Saving_and_loading_a_buffer_restores_its_pixels()
    {
        var path = Path.Combine(Path.GetTempPath(), $"blitzcs-buffer-{Guid.NewGuid():N}.bmp");
        try
        {
            WithDisplay(() =>
            {
                var buffer = LegacyGraphics.BackBuffer();
                LegacyGraphics.WritePixel(2, 5, 0x123456, buffer);
                LegacyGraphics.WritePixel(5, 2, 0x654321, buffer);
                Assert.Equal(1, LegacyGraphics.SaveBuffer(buffer, path));

                LegacyGraphics.WritePixel(2, 5, 0, buffer);
                LegacyGraphics.WritePixel(5, 2, 0, buffer);
                Assert.Equal(0, LegacyGraphics.LoadBuffer(buffer, path + ".missing"));
                Assert.Equal(0, LegacyGraphics.ReadPixel(2, 5, buffer) & 0xffffff);

                Assert.Equal(1, LegacyGraphics.LoadBuffer(buffer, path));
                Assert.Equal(0x123456, LegacyGraphics.ReadPixel(2, 5, buffer) & 0xffffff);
                Assert.Equal(0x654321, LegacyGraphics.ReadPixel(5, 2, buffer) & 0xffffff);
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [CanvasSmokeFact]
    public void Terrain_statistics_report_the_largest_terrain_render()
    {
        WithDisplay(() =>
        {
            // TerrainRep::render refines per camera: a bumpy terrain splits beyond its two base triangles.
            var terrain = LegacyGraphics.CreateTerrain(16);
            for (var z = 0; z <= 16; z++)
                for (var x = 0; x <= 16; x++)
                    LegacyGraphics.ModifyTerrain(terrain, x, z, ((x * 7 + z * 13) % 5) / 5f);
            var camera = LegacyGraphics.CreateCamera();
            LegacyScene.PositionEntity(camera, 8, 6, -4);
            LegacyScene.RotateEntity(camera, 45, 0, 0);
            LegacyGraphics.RenderWorld();
            var triangles = LegacyGraphics.TrisRendered();
            Assert.True(triangles > 2, $"rendered {triangles} triangles");
            Assert.True(LegacyGraphics.Stats3D(2) >= triangles);
            Assert.True(LegacyGraphics.Stats3D(1) >= 4);
            LegacyGraphics.UpdateWorld();
            Assert.Equal(0f, LegacyGraphics.Stats3D(0));
        });
    }

    [CanvasSmokeFact]
    public void Graphics3D_accepts_the_original_depths_and_rejects_unknown_modes()
    {
        WithDisplay(() =>
        {
            LegacyGraphics.Graphics3D(32, 32, 16, 2);
            Assert.Equal(32, LegacyGraphics.GraphicsWidth());
            LegacyGraphics.Graphics3D(32, 32, 24, 6);
            LegacyGraphics.Graphics3D(32, 32, 32, 3);
            LegacyGraphics.Graphics3D(32, 32, 0, 7);
            Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(32, 32, 0, 4));
            Assert.Throws<NotSupportedException>(() => LegacyGraphics.Graphics3D(32, 32, 8, 2));
        });
    }

    [CanvasSmokeFact]
    public void Origin_offsets_and_viewport_clips_2d_drawing_and_cls()
    {
        WithDisplay(() =>
        {
            LegacyGraphics.ClsColor(0, 0, 0);
            LegacyGraphics.Cls();

            LegacyGraphics.Origin(4, 3);
            LegacyGraphics.Color(255, 0, 0);
            LegacyGraphics.Rect(0, 0, 2, 2);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(4, 3).R);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(0, 0).R);
            LegacyGraphics.Plot(10, 10);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(14, 13).R);
            LegacyGraphics.Line(0, 20, 3, 20);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(4, 23).R);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(7, 23).R);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(8, 23).R);
            LegacyGraphics.Origin(0, 0);

            LegacyGraphics.Viewport(8, 8, 8, 8);
            LegacyGraphics.Color(0, 255, 0);
            LegacyGraphics.Rect(0, 0, 32, 32);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(8, 8).G);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(15, 15).G);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(7, 8).G);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(16, 15).G);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(4, 3).G);

            // Cls fills only the viewport.
            LegacyGraphics.ClsColor(0, 0, 255);
            LegacyGraphics.Cls();
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(10, 10).B);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(10, 10).G);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(4, 3).R);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(4, 3).B);

            // Restoring the whole buffer as viewport draws everywhere again.
            LegacyGraphics.Viewport(0, 0, 32, 32);
            LegacyGraphics.Color(255, 255, 255);
            LegacyGraphics.Rect(0, 0, 1, 1);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).G);

            LegacyGraphics.VWait();
            Assert.True(LegacyGraphics.ScanLine() >= 0);
        });
    }

    [CanvasSmokeFact]
    public void Front_buffer_shows_the_flipped_frame_and_drawing_on_it_keeps_the_back_buffer()
    {
        WithDisplay(() =>
        {
            var front = LegacyGraphics.FrontBuffer();
            LegacyGraphics.ClsColor(255, 0, 0);
            LegacyGraphics.Cls();
            LegacyGraphics.Flip(0);
            Assert.Equal(0xff0000, LegacyGraphics.ReadPixel(10, 10, front) & 0xffffff);

            LegacyGraphics.ClsColor(0, 0, 255);
            LegacyGraphics.Cls();
            LegacyGraphics.SetBuffer(front);
            LegacyGraphics.Color(0, 255, 0);
            LegacyGraphics.Rect(0, 0, 4, 4);
            Assert.Equal(0x00ff00, LegacyGraphics.ReadPixel(1, 1, front) & 0xffffff);
            Assert.Equal(0xff0000, LegacyGraphics.ReadPixel(10, 10, front) & 0xffffff);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(1, 1).B);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(1, 1).G);

            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.Flip(0);
            Assert.Equal(0x0000ff, LegacyGraphics.ReadPixel(1, 1, front) & 0xffffff);
        });
    }

    [CanvasSmokeFact]
    public void Render_world_tween_draws_captured_entities_between_capture_and_current_pose()
    {
        WithDisplay(() =>
        {
            var camera = LegacyGraphics.CreateCamera();
            LegacyGraphics.CameraClsColor(camera, 0, 0, 0);
            var cube = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityColor(cube, 255, 255, 255);
            LegacyGraphics.EntityFX(cube, 1);
            LegacyScene.ScaleEntity(cube, 2, 2, 2);
            LegacyScene.PositionEntity(cube, -5, 0, 10);
            LegacyGraphics.CaptureWorld();
            LegacyScene.PositionEntity(cube, 5, 0, 10);

            LegacyGraphics.RenderWorld(0);
            Assert.True(LegacyGraphics.ReadPixelForTesting(8, 16).R > 200);
            Assert.True(LegacyGraphics.ReadPixelForTesting(24, 16).R < 50);

            LegacyGraphics.RenderWorld(.5f);
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 16).R > 200);
            Assert.True(LegacyGraphics.ReadPixelForTesting(8, 16).R < 50);

            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(24, 16).R > 200);
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 16).R < 50);
            Assert.Equal(5f, LegacyScene.EntityX(cube));
        });
    }

    [CanvasSmokeFact]
    public void Render_world_tween_blends_entity_alpha_from_its_captured_value()
    {
        WithDisplay(() =>
        {
            var camera = LegacyGraphics.CreateCamera();
            LegacyGraphics.CameraClsColor(camera, 0, 0, 0);
            var cube = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityColor(cube, 255, 255, 255);
            LegacyGraphics.EntityFX(cube, 1);
            LegacyScene.ScaleEntity(cube, 2, 2, 2);
            LegacyScene.PositionEntity(cube, 0, 0, 10);
            LegacyGraphics.EntityAlpha(cube, 0);
            LegacyGraphics.CaptureWorld();
            LegacyGraphics.EntityAlpha(cube, 1);

            // Model::beginRender: alpha 0 captured, alpha 1 now.
            LegacyGraphics.RenderWorld(0);
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 16).R < 10);
            LegacyGraphics.RenderWorld(.5f);
            var half = LegacyGraphics.ReadPixelForTesting(16, 16).R;
            Assert.InRange(half, 100, 155);
            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 16).R > 245);
        });
    }

    [CanvasSmokeFact]
    public void Mirror_draws_the_world_reflected_through_its_plane_with_reversed_winding()
    {
        WithDisplay(() =>
        {
            var camera = LegacyGraphics.CreateCamera();
            LegacyGraphics.CameraClsColor(camera, 0, 0, 0);
            // A single-sided quad facing the camera: without reversed culling its reflection would vanish.
            var quad = LegacyGraphics.CreateMesh();
            var surface = LegacyGraphics.CreateSurface(quad);
            LegacyGraphics.AddVertex(surface, -2, 6, 10);
            LegacyGraphics.AddVertex(surface, 2, 6, 10);
            LegacyGraphics.AddVertex(surface, 2, 2, 10);
            LegacyGraphics.AddVertex(surface, -2, 2, 10);
            LegacyGraphics.AddTriangle(surface, 0, 1, 2);
            LegacyGraphics.AddTriangle(surface, 0, 2, 3);
            LegacyGraphics.EntityColor(quad, 255, 255, 255);
            LegacyGraphics.EntityFX(quad, 1);

            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 9).R > 200);
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 22).R < 50);

            var mirror = LegacyGraphics.CreateMirror();
            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 9).R > 200);
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 22).R > 200);

            LegacyScene.HideEntity(mirror);
            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 22).R < 50);

            LegacyScene.ShowEntity(mirror);
            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 22).R > 200);
            // Freeing a mirror drawn in the previous frame removes its reflection from the next one.
            LegacyGraphics.FreeEntity(mirror);
            LegacyGraphics.RenderWorld();
            Assert.True(LegacyGraphics.ReadPixelForTesting(16, 22).R < 50);
        });
    }

    private static readonly int[] CubeFaceColors = [0xff0000, 0x00ff00, 0x0000ff, 0xffff00, 0x00ffff, 0xff00ff];

    [CanvasSmokeFact]
    public void Cube_maps_sample_the_face_their_mode_selects_in_world_or_camera_space()
    {
        WithDisplay(() =>
        {
            var cube = LegacyGraphics.CreateTexture(4, 4, 1 + 128);
            for (var face = 0; face < 6; face++)
            {
                LegacyGraphics.SetCubeFace(cube, face);
                LegacyGraphics.SetBuffer(LegacyGraphics.TextureBuffer(cube));
                LegacyGraphics.ClsColor((CubeFaceColors[face] >> 16) & 255, (CubeFaceColors[face] >> 8) & 255, CubeFaceColors[face] & 255);
                LegacyGraphics.Cls();
            }
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.SetCubeFace(cube, 2);
            Assert.Equal(0x0000ff, LegacyGraphics.ReadPixel(1, 1, LegacyGraphics.TextureBuffer(cube)) & 0xffffff);

            var camera = LegacyGraphics.CreateCamera();
            LegacyScene.TurnEntity(camera, 0, 90, 0);
            var ahead = LegacyScene.CreatePivot(camera);
            LegacyScene.PositionEntity(ahead, 0, 0, 1);
            var forwardX = LegacyScene.EntityX(ahead, 1);
            var quad = CameraFacingQuad(camera);
            LegacyGraphics.EntityTexture(quad, cube);

            // World reflection of the view straight back: the face opposite the camera's heading.
            LegacyGraphics.RenderWorld();
            Assert.Equal(forwardX > 0 ? 0xff0000 : 0x0000ff, CenterColor());

            LegacyGraphics.SetCubeMode(cube, 1 + 4);
            LegacyGraphics.RenderWorld();
            Assert.Equal(0xffff00, CenterColor());

            LegacyGraphics.SetCubeMode(cube, 2 + 4);
            LegacyGraphics.RenderWorld();
            Assert.Equal(0xffff00, CenterColor());

            // Faces written after a draw reach the next draw.
            LegacyGraphics.SetCubeFace(cube, 3);
            LegacyGraphics.SetBuffer(LegacyGraphics.TextureBuffer(cube));
            LegacyGraphics.ClsColor(255, 255, 255);
            LegacyGraphics.Cls();
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.RenderWorld();
            Assert.Equal(0xffffff, CenterColor());
        });
    }

    [CanvasSmokeFact]
    public void Cube_map_files_hold_six_faces_side_by_side()
    {
        var file = Path.Combine(Path.GetTempPath(), $"blitzcs-cube-{Guid.NewGuid():N}.bmp");
        WithDisplay(() =>
        {
            try
            {
                var strip = LegacyGraphics.CreateImage(24, 4);
                LegacyGraphics.SetBuffer(LegacyGraphics.ImageBuffer(strip));
                for (var face = 0; face < 6; face++)
                {
                    LegacyGraphics.Color((CubeFaceColors[face] >> 16) & 255, (CubeFaceColors[face] >> 8) & 255, CubeFaceColors[face] & 255);
                    LegacyGraphics.Rect(face * 4, 0, 4, 4);
                }
                LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
                Assert.Equal(1, LegacyGraphics.SaveImage(strip, file));

                var cube = LegacyGraphics.LoadTexture(file, 1 + 128);
                Assert.Equal(4, LegacyGraphics.TextureWidth(cube));
                // A loaded cube map is left on the front face.
                Assert.Equal(0x00ff00, LegacyGraphics.ReadPixel(2, 2, LegacyGraphics.TextureBuffer(cube)) & 0xffffff);
                for (var face = 0; face < 6; face++)
                {
                    LegacyGraphics.SetCubeFace(cube, face);
                    Assert.Equal(CubeFaceColors[face], LegacyGraphics.ReadPixel(2, 2, LegacyGraphics.TextureBuffer(cube)) & 0xffffff);
                }

                var narrow = LegacyGraphics.CreateImage(10, 4);
                Assert.Equal(1, LegacyGraphics.SaveImage(narrow, file));
                Assert.Equal(0, LegacyGraphics.LoadTexture(file, 1 + 128));
            }
            finally { File.Delete(file); }
        });
    }

    [CanvasSmokeFact]
    public void Sphere_maps_look_up_the_camera_space_normal()
    {
        WithDisplay(() =>
        {
            var texture = LegacyGraphics.CreateTexture(3, 3, 1 + 64);
            var buffer = LegacyGraphics.TextureBuffer(texture);
            for (var y = 0; y < 3; y++)
                for (var x = 0; x < 3; x++)
                    LegacyGraphics.WritePixel(x, y, x == 1 && y == 1 ? unchecked((int)0xff0000ff) : unchecked((int)0xffff0000), buffer);
            var camera = LegacyGraphics.CreateCamera();
            var quad = CameraFacingQuad(camera);
            LegacyGraphics.EntityTexture(quad, texture);
            LegacyGraphics.RenderWorld();
            // A normal facing the camera maps to the centre of the sphere map; plain UVs (0,0) would be red.
            Assert.Equal(0x0000ff, CenterColor());
        });
    }

    [CanvasSmokeFact]
    public void Sphere_maps_transform_normals_by_the_inverse_transpose_under_non_uniform_scale()
    {
        WithDisplay(() =>
        {
            // Clamped 8x1 map: u below .75 is red, above it green.
            var texture = LegacyGraphics.CreateTexture(8, 1, 1 + 16 + 32 + 64);
            var buffer = LegacyGraphics.TextureBuffer(texture);
            for (var x = 0; x < 8; x++) LegacyGraphics.WritePixel(x, 0, x < 6 ? unchecked((int)0xffff0000) : unchecked((int)0xff00ff00), buffer);
            var camera = LegacyGraphics.CreateCamera();
            var quad = CameraFacingQuad(camera);
            var surface = LegacyGraphics.GetSurface(quad, 1);
            for (var vertex = 0; vertex < 4; vertex++) LegacyGraphics.VertexNormal(surface, vertex, 1, 0, -1);
            LegacyScene.ScaleEntity(quad, 4, 1, 1);
            LegacyGraphics.EntityTexture(quad, texture);
            LegacyGraphics.RenderWorld();
            // The inverse transpose gives the normal (1/4, 0, -1): u = .62. Scaling the normal like a position
            // would give (4, 0, -1): u = .985, green.
            Assert.Equal(0xff0000, CenterColor());
        });
    }

    [CanvasSmokeFact]
    public void Dot3_blend_writes_the_signed_dot_product_to_every_colour_channel()
    {
        WithDisplay(() =>
        {
            var texture = LegacyGraphics.CreateTexture(1, 1, 1);
            LegacyGraphics.WritePixel(0, 0, unchecked((int)0xffbf8080), LegacyGraphics.TextureBuffer(texture));
            LegacyGraphics.TextureBlend(texture, 4);
            var camera = LegacyGraphics.CreateCamera();
            var quad = CameraFacingQuad(camera);
            LegacyGraphics.EntityColor(quad, 255, 128, 128);
            LegacyGraphics.EntityTexture(quad, texture);
            LegacyGraphics.RenderWorld();
            // 4 * ((1 - .5)(.749 - .5) + ~0 + ~0) = .498 in red, green and blue.
            AssertColor((127, 127, 127), CenterColor());
        });
    }

    private static int CameraFacingQuad(int camera)
    {
        var quad = LegacyGraphics.CreateMesh(camera);
        var surface = LegacyGraphics.CreateSurface(quad);
        LegacyGraphics.AddVertex(surface, -20, 20, 10);
        LegacyGraphics.AddVertex(surface, 20, 20, 10);
        LegacyGraphics.AddVertex(surface, 20, -20, 10);
        LegacyGraphics.AddVertex(surface, -20, -20, 10);
        LegacyGraphics.AddTriangle(surface, 0, 1, 2);
        LegacyGraphics.AddTriangle(surface, 0, 2, 3);
        for (var vertex = 0; vertex < 4; vertex++) LegacyGraphics.VertexNormal(surface, vertex, 0, 0, -1);
        LegacyGraphics.EntityFX(quad, 1);
        return quad;
    }

    private static int CenterColor()
    {
        var pixel = LegacyGraphics.ReadPixelForTesting(16, 16);
        return (pixel.R << 16) | (pixel.G << 8) | pixel.B;
    }

    [CanvasSmokeFact]
    public void Quake3_bsp_levels_draw_lightmaps_ambient_and_emissive_vertex_colour()
    {
        var file = Path.Combine(Path.GetTempPath(), $"blitzcs-level-{Guid.NewGuid():N}.bsp");
        WithDisplay(() =>
        {
            try
            {
                File.WriteAllBytes(file, MinimalQuake3Bsp());
                var camera = LegacyGraphics.CreateCamera();
                LegacyGraphics.CameraClsColor(camera, 0, 0, 0);
                var level = LegacyGraphics.LoadBSP(file);
                Assert.NotEqual(0, level);
                Assert.Equal("BSP", LegacyGraphics.EntityClass(level));

                LegacyGraphics.RenderWorld();
                AssertColor((64, 128, 255), CenterColor());

                LegacyGraphics.BSPAmbientLight(level, 50, 50, 50);
                LegacyGraphics.RenderWorld();
                AssertColor((114, 178, 255), CenterColor());

                LegacyGraphics.BSPLighting(level, 0);
                LegacyGraphics.RenderWorld();
                AssertColor((255, 50, 50), CenterColor());

                File.WriteAllBytes(file, [1, 2, 3, 4]);
                Assert.Equal(0, LegacyGraphics.LoadBSP(file));
                Assert.Throws<InvalidOperationException>(() => LegacyGraphics.BSPLighting(camera, 1));
            }
            finally { File.Delete(file); }
        });
    }

    [CanvasSmokeFact]
    public void Quake3_bsp_levels_draw_only_faces_in_clusters_the_eye_can_see_and_collide_as_one_collider()
    {
        var file = Path.Combine(Path.GetTempPath(), $"blitzcs-level-{Guid.NewGuid():N}.bsp");
        WithDisplay(() =>
        {
            try
            {
                File.WriteAllBytes(file, TwoClusterQuake3Bsp());
                var camera = LegacyGraphics.CreateCamera();
                LegacyGraphics.CameraClsColor(camera, 0, 0, 0);
                var level = LegacyGraphics.LoadBSP(file);
                Assert.NotEqual(0, level);

                // The eye at z = 0 is in front of the plane: leaf 0, cluster 0, whose row does not see cluster 1.
                LegacyGraphics.RenderWorld();
                Assert.Equal(2, LegacyGraphics.TrisRendered());
                AssertColor((64, 128, 255), PixelColor(8, 16));
                AssertColor((0, 0, 0), PixelColor(24, 16));

                // Behind the plane the eye is in cluster 1, which sees both leaves.
                LegacyScene.PositionEntity(camera, 0, 0, -1);
                LegacyGraphics.RenderWorld();
                Assert.Equal(4, LegacyGraphics.TrisRendered());
                AssertColor((64, 128, 255), PixelColor(8, 16));
                AssertColor((64, 128, 255), PixelColor(24, 16));

                // Turned away, both leaves fail the frustum test.
                LegacyScene.TurnEntity(camera, 0, 180, 0);
                LegacyGraphics.RenderWorld();
                Assert.Equal(0, LegacyGraphics.TrisRendered());

                // Q3BSPRep::createCollider: a single MeshCollider whose triangles report surface 0 and index 0.
                LegacyScene.EntityPickMode(level, 2);
                Assert.Equal(level, LegacyGraphics.LinePick(5, 0, 0, 0, 0, 20));
                Assert.Equal(0, LegacyScene.PickedSurface());
                Assert.Equal(0, LegacyScene.PickedTriangle());
                Assert.Equal(10f, LegacyScene.PickedZ(), 3);
            }
            finally { File.Delete(file); }
        });
    }

    private static int PixelColor(int x, int y)
    {
        var pixel = LegacyGraphics.ReadPixelForTesting(x, y);
        return (pixel.R << 16) | (pixel.G << 8) | pixel.B;
    }

    private static byte[] TwoClusterQuake3Bsp()
    {
        var lumps = new byte[17][];
        for (var index = 0; index < lumps.Length; index++) lumps[index] = [];
        var texture = new byte[72];
        System.Text.Encoding.ASCII.GetBytes("textures/missing").CopyTo(texture, 0);
        BitConverter.GetBytes(1).CopyTo(texture, 68);
        lumps[1] = texture;
        // Quake 3 plane x = 0 is the Blitz plane z = 0; the front child (z >= 0) is leaf 0.
        lumps[2] = [.. BitConverter.GetBytes(1f), .. BitConverter.GetBytes(0f), .. BitConverter.GetBytes(0f), .. BitConverter.GetBytes(0f)];
        lumps[3] = Ints(0, -1, -2, -100, -100, -100, 100, 100, 100);
        // Leaf boxes hug their face (Blitz x -9..-1 and 1..9, z 5..15).
        lumps[4] = [.. Ints(0, 0, 5, 1, -5, 15, 9, 5, 0, 1, 0, 0), .. Ints(1, 0, 5, -9, -5, 15, -1, 5, 1, 1, 0, 0)];
        lumps[5] = Ints(0, 1);
        // Quake 3 (x, y, z) is Blitz (-y, z, x): face 0 spans Blitz x -8..-2 and face 1 x 2..8, both at z = 10.
        float[][] corners = [[10, 8, 3], [10, 2, 3], [10, 2, -3], [10, 8, -3], [10, -2, 3], [10, -8, 3], [10, -8, -3], [10, -2, -3]];
        using (var vertices = new MemoryStream())
        {
            foreach (var corner in corners)
            {
                foreach (var value in corner) vertices.Write(BitConverter.GetBytes(value));
                foreach (var value in new[] { 0f, 0f, .5f, .5f }) vertices.Write(BitConverter.GetBytes(value));
                foreach (var value in new[] { -1f, 0f, 0f }) vertices.Write(BitConverter.GetBytes(value));
                vertices.Write([255, 0, 0, 255]);
            }
            lumps[10] = vertices.ToArray();
        }
        lumps[11] = Ints(0, 1, 2, 0, 2, 3);
        var first = new int[26];
        first[2] = 1; first[4] = 4; first[6] = 6;
        var second = new int[26];
        second[2] = 1; second[3] = 4; second[4] = 4; second[6] = 6;
        lumps[13] = [.. Ints(first), .. Ints(second)];
        var lightMap = new byte[128 * 128 * 3];
        for (var index = 0; index < lightMap.Length; index += 3) { lightMap[index] = 64; lightMap[index + 1] = 128; lightMap[index + 2] = 255; }
        lumps[14] = lightMap;
        // Two clusters of one byte each: cluster 0's row is seen from both, cluster 1's only from cluster 1.
        lumps[16] = [.. Ints(2, 1), 0b11, 0b10];

        using var output = new MemoryStream();
        output.Write("IBSP"u8);
        output.Write(BitConverter.GetBytes(0x2e));
        var offset = 8 + 17 * 8;
        foreach (var lump in lumps)
        {
            output.Write(BitConverter.GetBytes(lump.Length == 0 ? 0 : offset));
            output.Write(BitConverter.GetBytes(lump.Length));
            offset += lump.Length;
        }
        foreach (var lump in lumps) output.Write(lump);
        return output.ToArray();
    }

    private static void AssertColor((int R, int G, int B) expected, int actual)
    {
        Assert.InRange((actual >> 16) & 255, expected.R - 3, expected.R + 3);
        Assert.InRange((actual >> 8) & 255, expected.G - 3, expected.G + 3);
        Assert.InRange(actual & 255, expected.B - 3, expected.B + 3);
    }

    /// <summary>A version 46 BSP: one node, two leaves sharing one lightmapped quad at Blitz z = 10.</summary>
    private static byte[] MinimalQuake3Bsp()
    {
        var lumps = new byte[17][];
        for (var index = 0; index < lumps.Length; index++) lumps[index] = [];
        var texture = new byte[72];
        System.Text.Encoding.ASCII.GetBytes("textures/missing").CopyTo(texture, 0);
        BitConverter.GetBytes(1).CopyTo(texture, 68);
        lumps[1] = texture;
        lumps[2] = new byte[16];
        // Node and leaf boxes enclose the face: Q3BSPRep::render culls them against the frustum.
        lumps[3] = Ints(0, -1, -2, -100, -100, -100, 100, 100, 100);
        lumps[4] = [.. Ints(0, 0, -100, -100, -100, 100, 100, 100, 0, 1, 0, 0), .. Ints(0, 0, -100, -100, -100, 100, 100, 100, 0, 1, 0, 0)];
        lumps[5] = Ints(0);
        // Quake 3 (x, y, z) is Blitz (-y, z, x): these corners are Blitz (-20, 20, 10) clockwise.
        float[][] corners = [[10, 20, 20], [10, -20, 20], [10, -20, -20], [10, 20, -20]];
        using (var vertices = new MemoryStream())
        {
            foreach (var corner in corners)
            {
                foreach (var value in corner) vertices.Write(BitConverter.GetBytes(value));
                foreach (var value in new[] { 0f, 0f, .5f, .5f }) vertices.Write(BitConverter.GetBytes(value));
                foreach (var value in new[] { -1f, 0f, 0f }) vertices.Write(BitConverter.GetBytes(value));
                vertices.Write([255, 0, 0, 255]);
            }
            lumps[10] = vertices.ToArray();
        }
        lumps[11] = Ints(0, 1, 2, 0, 2, 3);
        var face = new int[26];
        face[2] = 1; face[4] = 4; face[6] = 6;
        lumps[13] = Ints(face);
        var lightMap = new byte[128 * 128 * 3];
        for (var index = 0; index < lightMap.Length; index += 3) { lightMap[index] = 64; lightMap[index + 1] = 128; lightMap[index + 2] = 255; }
        lumps[14] = lightMap;

        using var output = new MemoryStream();
        output.Write("IBSP"u8);
        output.Write(BitConverter.GetBytes(0x2e));
        var offset = 8 + 17 * 8;
        foreach (var lump in lumps)
        {
            output.Write(BitConverter.GetBytes(lump.Length == 0 ? 0 : offset));
            output.Write(BitConverter.GetBytes(lump.Length));
            offset += lump.Length;
        }
        foreach (var lump in lumps) output.Write(lump);
        return output.ToArray();
    }

    private static byte[] Ints(params int[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

    private static void WithDisplay(Action test)
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(32, 32, 0, 2);
            test();
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    private sealed class CanvasSmokeFactAttribute : FactAttribute
    {
        public CanvasSmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real canvas smoke test.";
        }
    }
}
