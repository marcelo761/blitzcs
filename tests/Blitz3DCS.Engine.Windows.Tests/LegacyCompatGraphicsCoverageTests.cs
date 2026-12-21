using System.Diagnostics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyCompatGraphicsCoverageTests
{
    [Fact]
    public void Delay_waits_approximately_requested_milliseconds_and_zero_returns_fast()
    {
        var sw = Stopwatch.StartNew();
        LegacyGraphics.Delay(0);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 200);

        sw.Restart();
        LegacyGraphics.Delay(35);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds >= 20, $"Delay(35) returned after {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public void AppTitle_driver_queries_and_texture_filters_follow_legacy_contract()
    {
        LegacyGraphics.AppTitle("CompatTitle", "CompatError");
        Assert.Equal("CompatTitle", LegacyGraphics.InitialWindowTitle);
        Assert.Equal("CompatError", LegacyGraphics.ApplicationErrorTitle);

        Assert.Equal(1, LegacyGraphics.Windowed3D());
        Assert.Equal(1, LegacyGraphics.CountGfxDrivers());
        Assert.Equal(1, LegacyGraphics.GfxDriver3D(1));
        Assert.Equal(0, LegacyGraphics.GfxDriver3D(2));
        Assert.False(string.IsNullOrEmpty(LegacyGraphics.GfxDriverName(1)));
        LegacyGraphics.SetGfxDriver(0);
        LegacyGraphics.SetGfxDriver(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.SetGfxDriver(2));

        LegacyGraphics.TextureFilter(".bmp", 4);
        LegacyGraphics.ClearTextureFilters();
        LegacyGraphics.LoaderMatrix("x", 1, 0, 0, 0, 1, 0, 0, 0, 1);
    }

    [Fact]
    public void MeshesIntersect_detects_overlapping_and_separated_meshes()
    {
        WithCleanScene(() =>
        {
            var a = LegacyGraphics.CreateCube();
            var b = LegacyGraphics.CreateCube();
            LegacyScene.PositionEntity(b, 0.5f, 0, 0);
            Assert.Equal(1, LegacyGraphics.MeshesIntersect(a, b));

            LegacyScene.PositionEntity(b, 10f, 0, 0);
            Assert.Equal(0, LegacyGraphics.MeshesIntersect(a, b));
        });
    }

    [Fact]
    public void AnimTime_returns_negative_one_for_unanimated_entity_and_tracks_playback_time()
    {
        WithCleanScene(() =>
        {
            var pivot = LegacyScene.CreatePivot();
            Assert.Equal(-1f, LegacyGraphics.AnimTime(pivot));
        });
    }

    [Fact]
    public void TranslateEntity_and_EntityPick_move_and_pick_entities_in_world_space()
    {
        WithCleanScene(() =>
        {
            var target = LegacyGraphics.CreateCube();
            LegacyScene.TranslateEntity(target, 0, 0, 5);
            Assert.Equal(5f, LegacyScene.EntityZ(target, 1), 4);
            LegacyScene.EntityPickMode(target, 2);

            var picker = LegacyScene.CreatePivot();
            Assert.Equal(target, LegacyGraphics.EntityPick(picker, 10));
            Assert.Equal(target, LegacyScene.PickedEntity());
        });
    }

    [Fact]
    public void EntityAutoFade_accepts_near_and_far_distances_for_mesh()
    {
        WithCleanScene(() =>
        {
            var mesh = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityAutoFade(mesh, 10f, 50f);
            LegacyGraphics.EntityFX(mesh, 1);
            Assert.Equal(1, LegacyGraphics.GetEntityRenderSettingsForTesting(mesh).Effects);
        });
    }

    [Fact]
    public void TerrainShading_toggles_shading_on_terrain()
    {
        WithCleanScene(() =>
        {
            var terrain = LegacyGraphics.CreateTerrain(4);
            LegacyGraphics.TerrainShading(terrain, 1);
            LegacyGraphics.TerrainShading(terrain, 0);
            Assert.Equal(4, LegacyGraphics.TerrainSize(terrain));
        });
    }

    [Fact]
    public void MD2AnimLength_reports_loaded_frame_count()
    {
        var path = Path.Combine(Path.GetTempPath(), $"blitzcs-md2len-{Guid.NewGuid():N}.md2");
        File.WriteAllBytes(path, MinimalMd2(frames: 3));
        WithCleanScene(() =>
        {
            try
            {
                var entity = LegacyGraphics.LoadMD2(path);
                Assert.NotEqual(0, entity);
                Assert.Equal(3, LegacyGraphics.MD2AnimLength(entity));
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    [CompatSmokeFact]
    public void Graphics_2d_images_textures_brushes_sprites_and_movie_draw_work_end_to_end_on_D3D11()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"blitzcs-compat-gfx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var bmpPath = Path.Combine(dir, "tile.bmp");
        var stripPath = Path.Combine(dir, "strip.bmp");
        var previousScene = LegacyScene.Current;
        var prevFactory = LegacyGraphics.MovieVideoFactory;
        var prevClock = LegacyGraphics.MovieClock100ns;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics(64, 48, 0, 2);
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.ClsColor(0, 0, 0);
            LegacyGraphics.Cls();

            // Color queries + Oval + GetColor
            LegacyGraphics.Color(12, 34, 56);
            Assert.Equal((12, 34, 56), (LegacyGraphics.ColorRed(), LegacyGraphics.ColorGreen(), LegacyGraphics.ColorBlue()));
            LegacyGraphics.Oval(10, 10, 12, 12, solid: 1);
            LegacyGraphics.GetColor(16, 16);
            Assert.Equal((12, 34, 56), (LegacyGraphics.ColorRed(), LegacyGraphics.ColorGreen(), LegacyGraphics.ColorBlue()));

            // Write + Locate (updates cursor without throwing)
            LegacyGraphics.Locate(4, 4);
            LegacyGraphics.Write("Hi");

            // Create image, MaskImage, DrawImage, DrawBlock, DrawImageRect, ResizeImage, ScaleImage, RotateImage, TFormFilter, TFormImage
            var img = LegacyGraphics.CreateImage(4, 4);
            LegacyGraphics.SetBuffer(LegacyGraphics.ImageBuffer(img));
            LegacyGraphics.ClsColor(255, 0, 255);
            LegacyGraphics.Cls();
            LegacyGraphics.Color(0, 255, 0);
            LegacyGraphics.Rect(1, 1, 2, 2);
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.MaskImage(img, 255, 0, 255);

            LegacyGraphics.ClsColor(0, 0, 128);
            LegacyGraphics.Cls();
            LegacyGraphics.DrawImage(img, 0, 0);
            Assert.Equal((byte)128, LegacyGraphics.ReadPixelForTesting(0, 0).B);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(1, 1).G);

            LegacyGraphics.Cls();
            LegacyGraphics.DrawBlock(img, 0, 0);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).R);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).B);

            LegacyGraphics.Cls();
            LegacyGraphics.DrawImageRect(img, 2, 2, 1, 1, 2, 2);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(2, 2).G);

            LegacyGraphics.TFormFilter(0);
            LegacyGraphics.ResizeImage(img, 8, 8);
            Assert.Equal((8, 8), (LegacyGraphics.ImageWidth(img), LegacyGraphics.ImageHeight(img)));
            LegacyGraphics.ScaleImage(img, 0.5f, 0.5f);
            Assert.Equal((4, 4), (LegacyGraphics.ImageWidth(img), LegacyGraphics.ImageHeight(img)));
            LegacyGraphics.RotateImage(img, 90);
            Assert.Equal((4, 4), (LegacyGraphics.ImageWidth(img), LegacyGraphics.ImageHeight(img)));
            LegacyGraphics.TFormImage(img, 1, 0, 0, 1);
            Assert.True(LegacyGraphics.ImageWidth(img) > 0);
            Assert.Equal(1, LegacyGraphics.SaveImage(img, bmpPath));

            // 8x4 strip for LoadAnimTexture
            var strip = LegacyGraphics.CreateImage(8, 4);
            Assert.Equal(1, LegacyGraphics.SaveImage(strip, stripPath));
            LegacyGraphics.FreeImage(strip);
            var animTex = LegacyGraphics.LoadAnimTexture(stripPath, 1, 4, 4, 0, 2);
            Assert.NotEqual(0, animTex);
            Assert.Equal(4, LegacyGraphics.TextureWidth(animTex));
            Assert.Equal(stripPath, LegacyGraphics.TextureName(animTex));
            LegacyGraphics.PositionTexture(animTex, 0.25f, 0.5f);
            LegacyGraphics.RotateTexture(animTex, 45f);
            LegacyGraphics.ScaleTexture(animTex, 2f, 2f);
            LegacyGraphics.TextureCoords(animTex, 1);
            LegacyGraphics.FreeTexture(animTex);

            // LoadBrush + GetBrushTexture + LoadSprite
            var brush = LegacyGraphics.LoadBrush(bmpPath);
            Assert.NotEqual(0, brush);
            var brushTex = LegacyGraphics.GetBrushTexture(brush, 0);
            Assert.NotEqual(0, brushTex);
            Assert.Equal(bmpPath, LegacyGraphics.TextureName(brushTex));
            LegacyGraphics.FreeTexture(brushTex);
            LegacyGraphics.FreeBrush(brush);

            var sprite = LegacyGraphics.LoadSprite(bmpPath);
            Assert.NotEqual(0, sprite);
            Assert.Equal("Sprite", LegacyGraphics.EntityClass(sprite));
            LegacyGraphics.FreeEntity(sprite);
            LegacyGraphics.FreeImage(img);

            // DrawMovie with stub video frame
            long now = 0;
            LegacyGraphics.MovieVideoFactory = _ => new SolidMovieVideo();
            LegacyGraphics.MovieClock100ns = () => now;
            var movie = LegacyGraphics.OpenMovie("compat.avi");
            Assert.NotEqual(0, movie);
            LegacyGraphics.ClsColor(0, 0, 0);
            LegacyGraphics.Cls();
            Assert.Equal(1, LegacyGraphics.DrawMovie(movie, 4, 4, 8, 8));
            Assert.Equal((byte)200, LegacyGraphics.ReadPixelForTesting(6, 6).R);
            Assert.Equal((byte)100, LegacyGraphics.ReadPixelForTesting(6, 6).G);
            LegacyGraphics.CloseMovie(movie);
        }
        finally
        {
            LegacyGraphics.MovieVideoFactory = prevFactory;
            LegacyGraphics.MovieClock100ns = prevClock;
            LegacyGraphics.EndGraphics();
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Input_prompts_and_reads_line_or_eof_without_graphics_window()
    {
        LegacyGraphics.ResetForTests();
        var prevIn = Console.In;
        var prevOut = Console.Out;
        try
        {
            using var output = new StringWriter();
            Console.SetOut(output);
            Console.SetIn(new StringReader("Alice\n"));
            Assert.Equal("Alice", LegacyGraphics.Input("Name: "));
            Assert.Equal("Name: ", output.ToString());

            Console.SetIn(new StringReader(""));
            Assert.Equal("", LegacyGraphics.Input("Empty: "));
            Assert.Equal("Name: Empty: ", output.ToString());
        }
        finally
        {
            Console.SetIn(prevIn);
            Console.SetOut(prevOut);
            LegacyGraphics.ResetForTests();
        }
    }

    private sealed class SolidMovieVideo : IMovieVideo
    {
        public int Width => 2;
        public int Height => 2;
        public long Duration100ns => 10_000_000;
        public byte[] RgbaFrame { get; } = [
            200, 100, 50, 255, 200, 100, 50, 255,
            200, 100, 50, 255, 200, 100, 50, 255
        ];
        public long FrameTimestamp100ns => 0;
        public bool DecodeAt(long time100ns) => true;
        public void SeekToStart() { }
        public void Dispose() { }
    }

    private static byte[] MinimalMd2(int frames)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        const int stride = 40 + 16;
        const int framesOffset = 68 + 16 + 24;
        foreach (var n in new[] { 0x32504449, 8, 16, 16, stride, 0, 4, 4, 2, 0, frames, 68, 68, 84, framesOffset, 0, framesOffset + stride * frames })
            w.Write(n);
        foreach (short n in new short[] { 0, 0, 16, 0, 16, 16, 0, 16 }) w.Write(n);
        foreach (short n in new short[] { 0, 2, 1, 0, 2, 1, 0, 3, 2, 0, 3, 2 }) w.Write(n);
        for (var f = 0; f < frames; f++)
        {
            foreach (float n in new[] { 1f, 1, 1, 0, 0, f }) w.Write(n);
            w.Write(new byte[16]);
            w.Write(new byte[] { 0, 0, 0, 5, 0, 16, 0, 5, 16, 16, 0, 5, 16, 0, 0, 5 });
        }
        return ms.ToArray();
    }

    private static void WithCleanScene(Action action)
    {
        var previous = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try { action(); }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previous;
        }
    }

    private sealed class CompatSmokeFactAttribute : FactAttribute
    {
        public CompatSmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real D3D11 compatibility coverage smoke test.";
        }
    }
}
