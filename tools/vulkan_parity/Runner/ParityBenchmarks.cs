using System.Diagnostics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;

namespace VulkanParity;

internal static class ParityBenchmarks
{
    public static readonly IReadOnlyList<(string Name, Func<(double Pass1Ms, double Pass2Ms, int Frames)> Run)> All =
    [
        ("single_cube_flip0", BenchSingleCube),
        ("800_unique_cubes", Bench800UniqueCubes),
        ("800_copy_entity", Bench800CopyEntity),
        ("scpcb_smoke_900_sprites", BenchSmokeRoom900Sprites),
    ];

    private static (double, double, int) BenchSingleCube()
    {
        var cam = LegacyGraphics.CreateCamera();
        LegacyScene.Current.PositionEntity(cam, 0, 0, -5);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.CreateLight(1);

        var sw = Stopwatch.StartNew();
        double p1 = 0, p2 = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            sw.Restart();
            for (var f = 0; f < 600; f++)
            {
                LegacyScene.Current.TurnEntity(cube, 0.5f, 1.0f, 0.25f);
                LegacyGraphics.RenderWorld();
                LegacyGraphics.Flip(0);
            }
            if (pass == 0) p1 = sw.Elapsed.TotalMilliseconds;
            else p2 = sw.Elapsed.TotalMilliseconds;
        }
        return (p1, p2, 600);
    }

    private static (double, double, int) Bench800UniqueCubes()
    {
        var cam = LegacyGraphics.CreateCamera();
        LegacyScene.Current.PositionEntity(cam, 0, 0, -35);
        LegacyGraphics.CameraRange(cam, 0.5f, 200);
        LegacyGraphics.CreateLight(1);
        for (var i = 0; i < 800; i++)
        {
            var cube = LegacyGraphics.CreateCube();
            var tex = LegacyGraphics.CreateTexture(32, 32, 1);
            FillTexture(tex, 32, 32, (i * 37) & 255, (i * 73) & 255, (i * 19) & 255);
            LegacyGraphics.EntityTexture(cube, tex);
            var x = (i % 40) * 1.4f - 28f;
            var y = (i / 40) * 1.4f - 14f;
            LegacyScene.Current.PositionEntity(cube, x, y, (i % 5) * 2.0f);
        }

        var sw = Stopwatch.StartNew();
        double p1 = 0, p2 = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            sw.Restart();
            for (var f = 0; f < 600; f++)
            {
                LegacyGraphics.RenderWorld();
                LegacyGraphics.Flip(0);
            }
            if (pass == 0) p1 = sw.Elapsed.TotalMilliseconds;
            else p2 = sw.Elapsed.TotalMilliseconds;
        }
        return (p1, p2, 600);
    }

    private static (double, double, int) Bench800CopyEntity()
    {
        var cam = LegacyGraphics.CreateCamera();
        LegacyScene.Current.PositionEntity(cam, 0, 0, -35);
        LegacyGraphics.CameraRange(cam, 0.5f, 200);
        LegacyGraphics.CreateLight(1);
        var proto = LegacyGraphics.CreateCube();
        var tex = LegacyGraphics.CreateTexture(32, 32, 1);
        FillTexture(tex, 32, 32, 200, 140, 80);
        LegacyGraphics.EntityTexture(proto, tex);
        for (var i = 0; i < 800; i++)
        {
            var cube = i == 0 ? proto : LegacyGraphics.CopyEntity(proto);
            var x = (i % 40) * 1.4f - 28f;
            var y = (i / 40) * 1.4f - 14f;
            LegacyScene.Current.PositionEntity(cube, x, y, (i % 5) * 2.0f);
        }

        var sw = Stopwatch.StartNew();
        double p1 = 0, p2 = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            sw.Restart();
            for (var f = 0; f < 600; f++)
            {
                LegacyGraphics.RenderWorld();
                LegacyGraphics.Flip(0);
            }
            if (pass == 0) p1 = sw.Elapsed.TotalMilliseconds;
            else p2 = sw.Elapsed.TotalMilliseconds;
        }
        return (p1, p2, 600);
    }

    private static (double, double, int) BenchSmokeRoom900Sprites()
    {
        var cam = LegacyGraphics.CreateCamera();
        LegacyScene.Current.PositionEntity(cam, 0, 2, -16);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogRange(cam, 4, 40);
        var smokeTex = LegacyGraphics.CreateTexture(64, 64, 1 | 2 | 8);
        FillSmokeTexture(smokeTex, 64, 64);

        const int count = 900;
        var pivots = new int[count];
        for (var i = 0; i < count; i++)
        {
            var p = LegacyScene.Current.CreatePivot();
            var s = LegacyGraphics.CreateSprite(p);
            LegacyGraphics.EntityTexture(s, smokeTex);
            LegacyGraphics.EntityBlend(s, 1);
            LegacyGraphics.EntityAlpha(s, 0.25f + (i % 10) * 0.05f);
            LegacyScene.Current.PositionEntity(p, ((i * 13) % 30) - 15f, ((i * 7) % 10) - 2f, (i % 20) * 0.8f);
            pivots[i] = p;
        }

        var sw = Stopwatch.StartNew();
        double p1 = 0, p2 = 0;
        var cursor = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            sw.Restart();
            for (var f = 0; f < 600; f++)
            {
                for (var r = 0; r < 20; r++)
                {
                    var idx = cursor++ % count;
                    LegacyGraphics.FreeEntity(pivots[idx]);
                    var p = LegacyScene.Current.CreatePivot();
                    var s = LegacyGraphics.CreateSprite(p);
                    LegacyGraphics.EntityTexture(s, smokeTex);
                    LegacyGraphics.EntityBlend(s, 1);
                    LegacyGraphics.EntityAlpha(s, 0.35f);
                    LegacyScene.Current.PositionEntity(p, ((idx * 13) % 30) - 15f, ((idx * 7) % 10) - 2f, (idx % 20) * 0.8f);
                    pivots[idx] = p;
                }
                LegacyScene.Current.UpdateWorld();
                LegacyGraphics.RenderWorld();
                LegacyGraphics.Flip(0);
            }
            if (pass == 0) p1 = sw.Elapsed.TotalMilliseconds;
            else p2 = sw.Elapsed.TotalMilliseconds;
        }
        return (p1, p2, 600);
    }

    private static void FillTexture(int tex, int w, int h, int r, int g, int b)
    {
        var buf = LegacyGraphics.TextureBuffer(tex);
        LegacyGraphics.LockBuffer(buf);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var c = ((x ^ y) & 8) != 0 ? (0xff << 24) | (r << 16) | (g << 8) | b : (0xff << 24) | ((r / 2) << 16) | ((g / 2) << 8) | (b / 2);
                LegacyGraphics.WritePixelFast(x, y, c, buf);
            }
        LegacyGraphics.UnlockBuffer(buf);
    }

    private static void FillSmokeTexture(int tex, int w, int h)
    {
        var buf = LegacyGraphics.TextureBuffer(tex);
        LegacyGraphics.LockBuffer(buf);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var dx = (x + 0.5f) / w * 2 - 1;
                var dy = (y + 0.5f) / h * 2 - 1;
                var dist = MathF.Sqrt(dx * dx + dy * dy);
                var a = (int)Math.Clamp((1 - dist) * 255, 0, 255);
                var v = 180 + (int)(Math.Clamp(1 - dist, 0, 1) * 50);
                LegacyGraphics.WritePixelFast(x, y, (a << 24) | (v << 16) | (v << 8) | v, buf);
            }
        LegacyGraphics.UnlockBuffer(buf);
    }
}
