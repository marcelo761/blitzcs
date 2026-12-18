using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

public sealed class LegacyGraphicsTexturesWindowsSmokeTests
{
    [WindowsTextureSmokeFact]
    public void Procedural_texture_buffers_and_material_bindings_survive_caller_free_and_entity_copy()
    {
        RunSmoke();
    }

    [WindowsTextureSmokeFact]
    public void Independent_pixel_buffer_locks_allow_texture_queries_and_release_in_reverse_order()
    {
        RunIndependentPixelBufferLocks();
    }

    [WindowsTextureSmokeFact]
    public void FastExt_textures_render_to_the_selected_frame_with_optional_depth()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(64, 48, 0, 2);
            var back = LegacyGraphics.BackBuffer();
            LegacyGraphics.ClsColor(0, 0, 255);
            LegacyGraphics.Cls();

            var camera = LegacyGraphics.CreateCamera();
            LegacyGraphics.CameraViewport(camera, 0, 0, 80, 60);
            var near = LegacyGraphics.CreateCube();
            var far = LegacyGraphics.CreateCube();
            LegacyScene.Current.PositionEntity(near, 0, 0, 4);
            LegacyScene.Current.PositionEntity(far, 0, 0, 8);
            LegacyGraphics.EntityFX(near, 1);
            LegacyGraphics.EntityFX(far, 1);
            LegacyGraphics.EntityColor(near, 255, 0, 0);
            LegacyGraphics.EntityColor(far, 0, 255, 0);

            foreach (var flags in new[] { 4096, 8192, 4096 | 8192 })
            {
                var texture = LegacyGraphics.CreateTexture(80, 60, flags | 9, frames: 2);
                var buffer = LegacyGraphics.TextureBuffer(texture, 1);
                LegacyGraphics.SetBuffer(buffer);
                LegacyGraphics.CameraClsMode(camera, 1, 1);
                LegacyScene.ShowEntity(near);
                LegacyScene.HideEntity(far);
                LegacyGraphics.RenderWorld();
                Assert.Equal(0xff0000, LegacyGraphics.ReadPixel(40, 30) & 0xffffff);

                LegacyGraphics.CameraClsMode(camera, 0, 0);
                LegacyScene.HideEntity(near);
                LegacyScene.ShowEntity(far);
                LegacyGraphics.RenderWorld();
                Assert.Equal((flags & 8192) != 0 ? 0xff0000 : 0x00ff00, LegacyGraphics.ReadPixel(40, 30) & 0xffffff);
                LegacyGraphics.Cls_(0, 1);
                LegacyGraphics.RenderWorld();
                Assert.Equal(0x00ff00, LegacyGraphics.ReadPixel(40, 30) & 0xffffff);
                Assert.Equal(0, LegacyGraphics.ReadPixel(40, 30, LegacyGraphics.TextureBuffer(texture)) & 0xffffff);
                LegacyGraphics.FreeTexture(texture);
            }

            Assert.Equal(0x0000ff, LegacyGraphics.ReadPixel(32, 24, back) & 0xffffff);
            LegacyGraphics.SetBuffer(back);
            LegacyGraphics.CameraViewport(camera, 0, 0, 64, 48);
            LegacyGraphics.RenderWorld();
            Assert.Equal(0x00ff00, LegacyGraphics.ReadPixel(32, 24, back) & 0xffffff);
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    internal static void RunIndependentPixelBufferLocks()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(32, 32, 0, 2);
            VerifyIndependentPixelBufferLocks();
            LegacyGraphics.EndGraphics();
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    internal static void RunSmoke()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(96, 96, 0, 2);
            VerifyAnimatedTextureLoad();
            VerifyIndependentPixelBufferLocks();
            var backBuffer = LegacyGraphics.BackBuffer();
            Assert.Equal(backBuffer, LegacyGraphics.GraphicsBuffer());
            Assert.Throws<NotSupportedException>(() => LegacyGraphics.FrontBuffer());

            var texture = LegacyGraphics.CreateTexture(2, 2, flags: 2 | 16 | 32, frames: 2);
            Assert.Equal(2, LegacyGraphics.TextureWidth(texture));
            Assert.Equal(2, LegacyGraphics.TextureHeight(texture));
            var frame0 = LegacyGraphics.TextureBuffer(texture);
            var frame1 = LegacyGraphics.TextureBuffer(texture, 1);
            Assert.NotEqual(frame0, frame1);

            var brush = LegacyGraphics.CreateBrush();
            var empty = LegacyGraphics.GetBrushTexture(brush, 1);
            Assert.NotEqual(0, empty);
            Assert.Equal(string.Empty, LegacyGraphics.TextureName(empty));
            Assert.Equal(0, LegacyGraphics.TextureBuffer(empty));
            Assert.Equal(0, LegacyGraphics.TextureBuffer(texture, 2));
            LegacyGraphics.BrushTexture(brush, texture, frame: 1, index: 1);
            LegacyGraphics.BrushTexture(brush, empty, index: 1);
            var cleared = LegacyGraphics.GetBrushTexture(brush, 1);
            Assert.NotEqual(empty, cleared);
            Assert.Equal(string.Empty, LegacyGraphics.TextureName(cleared));
            LegacyGraphics.FreeTexture(cleared);
            LegacyGraphics.FreeTexture(empty);
            Assert.Throws<ArgumentException>(() => LegacyGraphics.TextureName(empty));
            LegacyGraphics.BrushTexture(brush, texture, frame: 1, index: 0);
            var brushTexture = LegacyGraphics.GetBrushTexture(brush);
            Assert.NotEqual(0, brushTexture);
            Assert.Equal(frame1, LegacyGraphics.TextureBuffer(brushTexture, 1));
            LegacyGraphics.TextureBlend(brushTexture, 3);
            LegacyGraphics.TextureBlend(texture, 0);
            LegacyGraphics.FreeTexture(brushTexture);

            LegacyGraphics.SetBuffer(frame0);
            Assert.Equal(frame0, LegacyGraphics.GraphicsBuffer());
            LegacyGraphics.LockBuffer();
            for (var y = 0; y < 2; y++)
                for (var x = 0; x < 2; x++)
                    LegacyGraphics.WritePixelFast(x, y, unchecked((int)0xFFFF8040));
            Assert.Equal(unchecked((int)0xFFFF8040), LegacyGraphics.ReadPixelFast(0, 0));
            LegacyGraphics.UnlockBuffer();

            LegacyGraphics.CopyRect(0, 0, 2, 2, 0, 0, frame0, frame1);
            LegacyGraphics.SetBuffer(frame1);
            LegacyGraphics.LockBuffer();
            Assert.Equal(unchecked((int)0xFFFF8040), LegacyGraphics.ReadPixelFast(0, 0));
            LegacyGraphics.UnlockBuffer();

            LegacyGraphics.ClearSelectedBuffer(0, 0, 0);
            LegacyGraphics.LockBuffer();
            Assert.Equal(unchecked((int)0xFF000000), LegacyGraphics.ReadPixelFast(0, 0));
            LegacyGraphics.UnlockBuffer();

            LegacyGraphics.SetBuffer(backBuffer);
            var camera = LegacyGraphics.CreateCamera();
            LegacyScene.Current.PositionEntity(camera, 0, 0, -5);
            LegacyGraphics.CameraRange(camera, 0.1f, 100);
            LegacyGraphics.CameraClsColor(camera, 8, 12, 16);

            var original = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityTexture(original, texture, frame: 0);
            LegacyGraphics.RenderWorld();
            var expectedMaterialPixel = LegacyGraphics.ReadPixelForTesting(48, 48);
            var background = LegacyGraphics.ReadPixelForTesting(2, 2);
            Assert.NotEqual(background, expectedMaterialPixel);

            // Texture copies share their Rep in Blitz3D. Changes remain visible to
            // already-bound materials, while freeing the caller retains their frames.
            LegacyGraphics.TextureBlend(texture, 3);
            LegacyGraphics.RenderWorld();
            var changedMaterialPixel = LegacyGraphics.ReadPixelForTesting(48, 48);
            Assert.NotEqual(expectedMaterialPixel, changedMaterialPixel);
            var clone = LegacyGraphics.CopyEntity(original);
            LegacyGraphics.FreeTexture(texture);
            LegacyGraphics.FreeEntity(original);
            LegacyGraphics.RenderWorld();
            Assert.Equal(changedMaterialPixel, LegacyGraphics.ReadPixelForTesting(48, 48));

            LegacyGraphics.FreeEntity(clone);
            LegacyGraphics.EndGraphics();
        }
        finally
        {
            LegacyGraphics.EndGraphics();
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    private static void VerifyIndependentPixelBufferLocks()
    {
        var image = LegacyGraphics.CreateImage(2, 2);
        var imageBuffer = LegacyGraphics.ImageBuffer(image);
        var texture = LegacyGraphics.CreateTexture(3, 2, flags: 2);
        var textureBuffer = LegacyGraphics.TextureBuffer(texture);
        try
        {
            LegacyGraphics.LockBuffer(imageBuffer);
            try
            {
                LegacyGraphics.LockBuffer(imageBuffer);
                LegacyGraphics.WritePixelFast(1, 1, unchecked((int)0xFF102030), imageBuffer);
                LegacyGraphics.UnlockBuffer(imageBuffer);
                Assert.Equal(unchecked((int)0xFF102030), LegacyGraphics.ReadPixelFast(1, 1, imageBuffer));
                LegacyGraphics.LockBuffer(textureBuffer);
                try
                {
                    Assert.Equal(textureBuffer, LegacyGraphics.TextureBuffer(texture));
                    Assert.Equal(3, LegacyGraphics.TextureWidth(texture));
                    Assert.Equal(2, LegacyGraphics.TextureHeight(texture));
                    Assert.Equal(string.Empty, LegacyGraphics.TextureName(texture));
                    Assert.Equal(imageBuffer, LegacyGraphics.ImageBuffer(image));
                    Assert.Equal(LegacyGraphics.BackBuffer(), LegacyGraphics.GraphicsBuffer());

                    LegacyGraphics.WritePixelFast(0, 0, unchecked((int)0xFFFF2040), imageBuffer);
                    LegacyGraphics.WritePixelFast(2, 1, unchecked((int)0xFF40A0E0), textureBuffer);
                    Assert.Equal(unchecked((int)0xFFFF2040), LegacyGraphics.ReadPixelFast(0, 0, imageBuffer));
                    Assert.Equal(unchecked((int)0xFF40A0E0), LegacyGraphics.ReadPixelFast(2, 1, textureBuffer));
                }
                finally
                {
                    LegacyGraphics.UnlockBuffer(textureBuffer);
                }
            }
            finally
            {
                LegacyGraphics.UnlockBuffer(imageBuffer);
            }
        }
        finally
        {
            LegacyGraphics.FreeImage(image);
            LegacyGraphics.FreeTexture(texture);
        }
    }

    private static void VerifyAnimatedTextureLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"blitzcs-anim-texture-{Guid.NewGuid():N}.bmp");
        var texture = 0;
        try
        {
            File.WriteAllBytes(path, CreateTextureSheetBmp());
            texture = LegacyGraphics.LoadAnimTexture(path, flags: 4, width: 2, height: 1, first: 0, count: 4);
            Assert.NotEqual(0, texture);
            Assert.Equal(path, LegacyGraphics.TextureName(texture));
            Assert.Equal(2, LegacyGraphics.TextureWidth(texture));
            Assert.Equal(1, LegacyGraphics.TextureHeight(texture));

            var expected = new[]
            {
                new[] { unchecked((int)0xFFFF0000), unchecked((int)0xFF00FF00) },
                new[] { unchecked((int)0xFFFFFFFF), unchecked((int)0xFF00FFFF) },
                new[] { unchecked((int)0xFFFFFF00), unchecked((int)0xFFFF00FF) },
                new[] { unchecked((int)0x00000000), unchecked((int)0xFF0000FF) }
            };
            for (var frame = 0; frame < expected.Length; frame++)
            {
                var buffer = LegacyGraphics.TextureBuffer(texture, frame);
                LegacyGraphics.LockBuffer(buffer);
                try
                {
                    Assert.Equal(expected[frame][0], LegacyGraphics.ReadPixelFast(0, 0, buffer));
                    Assert.Equal(expected[frame][1], LegacyGraphics.ReadPixelFast(1, 0, buffer));
                }
                finally { LegacyGraphics.UnlockBuffer(buffer); }
            }
        }
        finally
        {
            if (texture != 0) LegacyGraphics.FreeTexture(texture);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static byte[] CreateTextureSheetBmp()
    {
        const int width = 4, height = 2, pixelOffset = 54, rowBytes = width * 3;
        var bmp = new byte[pixelOffset + rowBytes * height];
        "BM"u8.CopyTo(bmp);
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(pixelOffset).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        BitConverter.GetBytes(rowBytes * height).CopyTo(bmp, 34);

        byte[][] logicalRows =
        [
            [255, 0, 0, 0, 255, 0, 255, 255, 255, 0, 255, 255],
            [255, 255, 0, 255, 0, 255, 0, 0, 0, 0, 0, 255]
        ];
        for (var fileRow = 0; fileRow < height; fileRow++)
        {
            var source = logicalRows[height - fileRow - 1];
            var destination = pixelOffset + fileRow * rowBytes;
            for (var x = 0; x < width; x++)
            {
                bmp[destination + x * 3] = source[x * 3 + 2];
                bmp[destination + x * 3 + 1] = source[x * 3 + 1];
                bmp[destination + x * 3 + 2] = source[x * 3];
            }
        }
        return bmp;
    }

    private sealed class WindowsTextureSmokeFactAttribute : FactAttribute
    {
        public WindowsTextureSmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real texture/device smoke test.";
        }
    }
}
