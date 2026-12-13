using System.Reflection;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsImageOperationsTests
{
    [Fact]
    public void Public_contracts_match_blitz3d_profile_signatures_and_defaults()
    {
        AssertContract(nameof(LegacyGraphics.CopyImage), typeof(int),
            [(typeof(int), false, null)]);
        AssertContract(nameof(LegacyGraphics.ImageXHandle), typeof(int),
            [(typeof(int), false, null)]);
        AssertContract(nameof(LegacyGraphics.ImageYHandle), typeof(int),
            [(typeof(int), false, null)]);
        AssertContract(nameof(LegacyGraphics.GrabImage), typeof(void),
            [(typeof(int), false, null), (typeof(int), false, null), (typeof(int), false, null), (typeof(int), true, 0)]);
        AssertContract(nameof(LegacyGraphics.DrawBlockRect), typeof(void),
            [
                (typeof(int), false, null), (typeof(int), false, null), (typeof(int), false, null),
                (typeof(int), false, null), (typeof(int), false, null), (typeof(int), false, null),
                (typeof(int), false, null), (typeof(int), true, 0)
            ]);
        AssertContract(nameof(LegacyGraphics.TileImage), typeof(void),
            [(typeof(int), false, null), (typeof(int), true, 0), (typeof(int), true, 0), (typeof(int), true, 0)]);
        AssertContract(nameof(LegacyGraphics.TileBlock), typeof(void),
            [(typeof(int), false, null), (typeof(int), true, 0), (typeof(int), true, 0), (typeof(int), true, 0)]);
    }

    [Fact]
    public void ImageXHandle_and_ImageYHandle_reflect_default_auto_mid_explicit_and_mid_handles()
    {
        WithCleanState(() =>
        {
            var texture1 = new LegacyGraphics.TextureRep(920_001, 9, 7, 2, []);
            var texture2 = new LegacyGraphics.TextureRep(920_002, 10, 5, 2, []);
            var texture3 = new LegacyGraphics.TextureRep(920_003, 10, 5, 2, []);
            LegacyGraphics.RegisterTextureForTesting(texture1);
            LegacyGraphics.RegisterTextureForTesting(texture2);
            LegacyGraphics.RegisterTextureForTesting(texture3);

            var image = LegacyGraphics.RegisterImageForTesting(texture1.Handle, 9, 7, 1);
            Assert.Equal(0, LegacyGraphics.ImageXHandle(image));
            Assert.Equal(0, LegacyGraphics.ImageYHandle(image));

            LegacyGraphics.HandleImage(image, 7, -3);
            Assert.Equal(7, LegacyGraphics.ImageXHandle(image));
            Assert.Equal(-3, LegacyGraphics.ImageYHandle(image));

            LegacyGraphics.MidHandle(image);
            Assert.Equal(4, LegacyGraphics.ImageXHandle(image));
            Assert.Equal(3, LegacyGraphics.ImageYHandle(image));

            LegacyGraphics.AutoMidHandle(1);
            var autoMidImage = LegacyGraphics.RegisterImageWithDefaultHandleForTesting(texture2.Handle, 10, 5, 1);
            Assert.Equal(5, LegacyGraphics.ImageXHandle(autoMidImage));
            Assert.Equal(2, LegacyGraphics.ImageYHandle(autoMidImage));

            LegacyGraphics.AutoMidHandle(0);
            var defaultImage = LegacyGraphics.RegisterImageWithDefaultHandleForTesting(texture3.Handle, 10, 5, 1);
            Assert.Equal(0, LegacyGraphics.ImageXHandle(defaultImage));
            Assert.Equal(0, LegacyGraphics.ImageYHandle(defaultImage));

            LegacyGraphics.FreeImage(image);
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageXHandle(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageYHandle(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageXHandle(image));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageYHandle(image));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageXHandle(999_999));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageYHandle(999_999));
        });
    }

    [Fact]
    public void Image_operations_validate_handle_and_frame_before_requiring_renderer()
    {
        WithCleanState(() =>
        {
            var texture = new LegacyGraphics.TextureRep(920_101, 8, 6, 2, []);
            LegacyGraphics.RegisterTextureForTesting(texture);
            var image = LegacyGraphics.RegisterImageForTesting(texture.Handle, 8, 6, 2);

            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CopyImage(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GrabImage(0, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.DrawBlockRect(0, 0, 0, 0, 0, 4, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileImage(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileBlock(0));

            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GrabImage(image, 0, 0, frame: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GrabImage(image, 0, 0, frame: 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.DrawBlockRect(image, 0, 0, 0, 0, 4, 4, frame: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.DrawBlockRect(image, 0, 0, 0, 0, 4, 4, frame: 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileImage(image, 0, 0, frame: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileImage(image, 0, 0, frame: 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileBlock(image, 0, 0, frame: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileBlock(image, 0, 0, frame: 2));

            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.CopyImage(image));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.GrabImage(image, 0, 0, frame: 1));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.DrawBlockRect(image, 0, 0, 0, 0, 4, 4, frame: 1));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.TileImage(image, 0, 0, frame: 1));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.TileBlock(image, 0, 0, frame: 1));

            LegacyGraphics.FreeImage(image);
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.CopyImage(image));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.GrabImage(image, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.DrawBlockRect(image, 0, 0, 0, 0, 4, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileImage(image));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.TileBlock(image));
        });
    }

    [Fact]
    public void ClipImageRect_applies_handle_and_clips_source_and_destination_bounds()
    {
        Assert.Equal(new LegacyGraphics.CopyRegion(1, 2, 18, 17, 4, 5),
            LegacyGraphics.ClipImageRect(1, 2, 4, 5, 20, 20, 10, 10, 2, 3, 32, 32));

        Assert.Equal(new LegacyGraphics.CopyRegion(0, 1, 7, 5, 3, 2),
            LegacyGraphics.ClipImageRect(-2, 1, 5, 2, 3, 4, 4, 4, -2, -1, 16, 16));

        // Combined negative source and negative destination clipping preserves alignment.
        Assert.Equal(new LegacyGraphics.CopyRegion(0, 1, 1, 0, 4, 3),
            LegacyGraphics.ClipImageRect(-1, 0, 5, 5, 0, -1, 4, 4, 0, 0, 10, 10));
        Assert.Equal(new LegacyGraphics.CopyRegion(1, 1, 0, 0, 3, 3),
            LegacyGraphics.ClipImageRect(-1, 0, 5, 5, -2, -1, 4, 4, 0, 0, 10, 10));

        // Right/bottom overhang on both source and destination.
        Assert.Equal(new LegacyGraphics.CopyRegion(3, 2, 8, 7, 2, 2),
            LegacyGraphics.ClipImageRect(3, 2, 10, 10, 8, 7, 6, 4, 0, 0, 10, 10));

        // Empty, negative, off-source, off-target, and extreme coordinates produce an empty region.
        Assert.Equal(default, LegacyGraphics.ClipImageRect(0, 0, 0, 4, 0, 0, 8, 8, 0, 0, 16, 16));
        Assert.Equal(default, LegacyGraphics.ClipImageRect(0, 0, 4, -2, 0, 0, 8, 8, 0, 0, 16, 16));
        Assert.Equal(default, LegacyGraphics.ClipImageRect(8, 0, 4, 4, 0, 0, 8, 8, 0, 0, 16, 16));
        Assert.Equal(default, LegacyGraphics.ClipImageRect(0, 0, 4, 4, 20, 0, 8, 8, 0, 0, 16, 16));
        Assert.Equal(default, LegacyGraphics.ClipImageRect(0, 0, 4, 4, int.MinValue, 0, 8, 8, int.MaxValue, 0, 16, 16));
        Assert.Equal(default, LegacyGraphics.ClipImageRect(int.MinValue, 0, int.MaxValue, 4, 0, 0, 8, 8, 0, 0, 16, 16));
    }

    [Fact]
    public void ClipGrabRegion_applies_image_handle_and_clips_against_source_buffer()
    {
        Assert.Equal(new LegacyGraphics.CopyRegion(10, 20, 0, 0, 8, 6),
            LegacyGraphics.ClipGrabRegion(10, 20, 8, 6, 0, 0, 64, 64));

        Assert.Equal(new LegacyGraphics.CopyRegion(7, 16, 0, 0, 8, 6),
            LegacyGraphics.ClipGrabRegion(10, 20, 8, 6, 3, 4, 64, 64));

        // Left/top overhang shifts the destination offset inside the image.
        Assert.Equal(new LegacyGraphics.CopyRegion(0, 0, 3, 3, 5, 3),
            LegacyGraphics.ClipGrabRegion(1, 2, 8, 6, 4, 5, 64, 64));

        // Right/bottom overhang clips the copied size.
        Assert.Equal(new LegacyGraphics.CopyRegion(60, 62, 0, 0, 4, 2),
            LegacyGraphics.ClipGrabRegion(60, 62, 8, 6, 0, 0, 64, 64));

        // Image larger than source overhangs both left and right edges.
        Assert.Equal(new LegacyGraphics.CopyRegion(0, 0, 2, 0, 4, 4),
            LegacyGraphics.ClipGrabRegion(-2, 0, 10, 4, 0, 0, 4, 4));

        // Completely outside or extreme coordinates produce an empty region without overflow.
        Assert.Equal(default, LegacyGraphics.ClipGrabRegion(64, 0, 8, 6, 0, 0, 64, 64));
        Assert.Equal(default, LegacyGraphics.ClipGrabRegion(-8, 0, 8, 6, 0, 0, 64, 64));
        Assert.Equal(default, LegacyGraphics.ClipGrabRegion(int.MinValue, 0, 8, 6, int.MaxValue, 0, 64, 64));
        Assert.Equal(default, LegacyGraphics.ClipGrabRegion(int.MaxValue, 0, 8, 6, int.MinValue, 0, 64, 64));
    }

    [Fact]
    public void GrabIntoPixels_copies_aligned_pixels_applies_mask_and_preserves_unclipped_border()
    {
        byte[] source =
        [
            0, 0, 0, 255,       10, 20, 30, 255,    255, 0, 255, 255,   40, 50, 60, 255,
            70, 80, 90, 255,    0, 0, 0, 255,       100, 110, 120, 255, 255, 0, 255, 255,
            130, 140, 150, 255, 160, 170, 180, 255, 190, 200, 210, 255, 220, 230, 240, 255
        ];

        // Default black mask with handle (1, 1) at (1, 1) grabs source [0..3) x [0..2).
        var defaultMasked = new byte[3 * 2 * 4];
        LegacyGraphics.GrabIntoPixels(source, 4, 3, defaultMasked, 3, 2,
            x: 1, y: 1, handleX: 1, handleY: 1, maskRed: 0, maskGreen: 0, maskBlue: 0);
        Assert.Equal(new byte[]
        {
            0, 0, 0, 0,      10, 20, 30, 255,  255, 0, 255, 255,
            70, 80, 90, 255, 0, 0, 0, 0,       100, 110, 120, 255
        }, defaultMasked);

        // Custom magenta mask keeps black pixels opaque and makes magenta pixels transparent.
        var magentaMasked = new byte[3 * 2 * 4];
        LegacyGraphics.GrabIntoPixels(source, 4, 3, magentaMasked, 3, 2,
            x: 1, y: 1, handleX: 1, handleY: 1, maskRed: 255, maskGreen: 0, maskBlue: 255);
        Assert.Equal(new byte[]
        {
            0, 0, 0, 255,    10, 20, 30, 255,  255, 0, 255, 0,
            70, 80, 90, 255, 0, 0, 0, 255,     100, 110, 120, 255
        }, magentaMasked);

        // Partial off-edge grab leaves unclipped destination pixels intact.
        var partial = new byte[3 * 2 * 4];
        for (var i = 0; i < partial.Length; i += 4)
        {
            partial[i] = 9;
            partial[i + 1] = 8;
            partial[i + 2] = 7;
            partial[i + 3] = 6;
        }
        LegacyGraphics.GrabIntoPixels(source, 4, 3, partial, 3, 2,
            x: 0, y: 0, handleX: 1, handleY: 1, maskRed: 0, maskGreen: 0, maskBlue: 0);
        Assert.Equal(new byte[]
        {
            9, 8, 7, 6, 9, 8, 7, 6, 9, 8, 7, 6,
            9, 8, 7, 6, 0, 0, 0, 0, 10, 20, 30, 255
        }, partial);

        // Self-overlapping grab buffers source rows before pasting so shifting right does not smear.
        byte[] self = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255];
        LegacyGraphics.GrabIntoPixels(self, 3, 1, self, 3, 1,
            x: -1, y: 0, handleX: 0, handleY: 0, maskRed: 0, maskGreen: 0, maskBlue: 0);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 0, 0, 255, 0, 255, 0, 255 }, self);
    }

    [Theory]
    [InlineData(0, 0, 10, 0)]
    [InlineData(3, 0, 10, -7)]
    [InlineData(10, 0, 10, 0)]
    [InlineData(13, 0, 10, -7)]
    [InlineData(-3, 0, 10, -3)]
    [InlineData(-10, 0, 10, 0)]
    [InlineData(-13, 0, 10, -3)]
    [InlineData(0, 3, 10, -3)]
    [InlineData(0, -3, 10, -7)]
    [InlineData(5, 5, 10, 0)]
    [InlineData(4, 7, 10, -3)]
    [InlineData(0, 0, 1, 0)]
    [InlineData(int.MinValue, int.MaxValue, 10, -5)]
    [InlineData(int.MaxValue, int.MinValue, 10, -5)]
    public void ComputeTileStart_wraps_positive_negative_and_extreme_offsets(int origin, int handle, int tileSize, int expected)
    {
        Assert.Equal(expected, LegacyGraphics.ComputeTileStart(origin, handle, tileSize));
    }

    [Fact]
    public void ComputeTileStart_rejects_nonpositive_tile_size()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ComputeTileStart(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ComputeTileStart(0, 0, -4));
    }

    [Theory]
    [InlineData(0, 0, 4, 4, 0, 0, 8, 8)]
    [InlineData(3, 5, 4, 3, 0, 0, 10, 7)]
    [InlineData(-7, -2, 5, 4, 2, 3, 11, 9)]
    [InlineData(2, 1, 16, 12, 5, 4, 6, 5)]
    [InlineData(17, -9, 1, 1, 3, -2, 4, 3)]
    public void ComputeTileRegions_covers_every_target_pixel_once_with_modulo_aligned_source(
        int x, int y, int imageWidth, int imageHeight, int handleX, int handleY, int targetWidth, int targetHeight)
    {
        var regions = LegacyGraphics.ComputeTileRegions(x, y, imageWidth, imageHeight, handleX, handleY, targetWidth, targetHeight);
        Assert.NotEmpty(regions);

        var visits = new int[targetWidth, targetHeight];
        var mappedX = new int[targetWidth, targetHeight];
        var mappedY = new int[targetWidth, targetHeight];

        foreach (var region in regions)
        {
            Assert.True(region.Width > 0 && region.Height > 0);
            Assert.InRange(region.SourceX, 0, imageWidth - region.Width);
            Assert.InRange(region.SourceY, 0, imageHeight - region.Height);
            Assert.InRange(region.DestinationX, 0, targetWidth - region.Width);
            Assert.InRange(region.DestinationY, 0, targetHeight - region.Height);

            for (var row = 0; row < region.Height; row++)
            for (var column = 0; column < region.Width; column++)
            {
                var px = region.DestinationX + column;
                var py = region.DestinationY + row;
                visits[px, py]++;
                mappedX[px, py] = region.SourceX + column;
                mappedY[px, py] = region.SourceY + row;
            }
        }

        var originX = (long)x - handleX;
        var originY = (long)y - handleY;
        for (var py = 0; py < targetHeight; py++)
        for (var px = 0; px < targetWidth; px++)
        {
            Assert.Equal(1, visits[px, py]);
            var expectedSx = (int)(((px - originX) % imageWidth + imageWidth) % imageWidth);
            var expectedSy = (int)(((py - originY) % imageHeight + imageHeight) % imageHeight);
            Assert.Equal(expectedSx, mappedX[px, py]);
            Assert.Equal(expectedSy, mappedY[px, py]);
        }
    }

    [Fact]
    public void ComputeTileRegions_returns_empty_for_nonpositive_target_dimensions()
    {
        Assert.Empty(LegacyGraphics.ComputeTileRegions(0, 0, 4, 4, 0, 0, 0, 8));
        Assert.Empty(LegacyGraphics.ComputeTileRegions(0, 0, 4, 4, 0, 0, 8, 0));
        Assert.Empty(LegacyGraphics.ComputeTileRegions(0, 0, 4, 4, 0, 0, -4, 8));
    }

    [WindowsImageOperationsSmokeFact]
    public void Copy_grab_draw_block_rect_and_tile_commands_work_end_to_end_on_D3D11()
    {
        RunSmoke();
    }

    internal static void RunSmoke()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        var source = 0;
        var copy = 0;
        var grabbed = 0;
        try
        {
            LegacyGraphics.Graphics3D(16, 16, 0, 2);

            // Multi-frame image with custom handle and custom magenta mask.
            source = LegacyGraphics.CreateImage(2, 2, frames: 2);
            LegacyGraphics.HandleImage(source, 1, 0);
            Assert.Equal((1, 0), (LegacyGraphics.ImageXHandle(source), LegacyGraphics.ImageYHandle(source)));

            var frame0 = LegacyGraphics.ImageBuffer(source, 0);
            var frame1 = LegacyGraphics.ImageBuffer(source, 1);
            LegacyGraphics.LockBuffer(frame0);
            LegacyGraphics.WritePixelFast(0, 0, unchecked((int)0xFFFF00FF), frame0); // magenta
            LegacyGraphics.WritePixelFast(1, 0, unchecked((int)0xFFFF0000), frame0); // red
            LegacyGraphics.WritePixelFast(0, 1, unchecked((int)0xFF00FF00), frame0); // green
            LegacyGraphics.WritePixelFast(1, 1, unchecked((int)0xFF000000), frame0); // black
            LegacyGraphics.UnlockBuffer(frame0);

            LegacyGraphics.LockBuffer(frame1);
            LegacyGraphics.WritePixelFast(0, 0, unchecked((int)0xFF0000FF), frame1);
            LegacyGraphics.WritePixelFast(1, 0, unchecked((int)0xFFFFFF00), frame1);
            LegacyGraphics.WritePixelFast(0, 1, unchecked((int)0xFF00FFFF), frame1);
            LegacyGraphics.WritePixelFast(1, 1, unchecked((int)0xFFFFFFFF), frame1);
            LegacyGraphics.UnlockBuffer(frame1);

            LegacyGraphics.MaskImage(source, 255, 0, 255);

            // CopyImage preserves frames, handle, and mask even when AutoMidHandle is enabled.
            LegacyGraphics.AutoMidHandle(1);
            copy = LegacyGraphics.CopyImage(source);
            LegacyGraphics.AutoMidHandle(0);
            Assert.NotEqual(source, copy);
            Assert.Equal((2, 2), (LegacyGraphics.ImageWidth(copy), LegacyGraphics.ImageHeight(copy)));
            Assert.Equal((1, 0), (LegacyGraphics.ImageXHandle(copy), LegacyGraphics.ImageYHandle(copy)));

            // DrawBlockRect ignores the color key and applies the image handle.
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            LegacyGraphics.ClsColor(0, 0, 200);
            LegacyGraphics.Cls();
            LegacyGraphics.DrawBlockRect(copy, 5, 4, 0, 0, 2, 1, frame: 0);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(4, 4).R);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(4, 4).B);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(5, 4).R);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(5, 4).B);
            Assert.Equal((byte)200, LegacyGraphics.ReadPixelForTesting(4, 5).B);

            // TileImage respects transparency (magenta stays background blue); TileBlock overwrites it.
            LegacyGraphics.ClsColor(0, 0, 200);
            LegacyGraphics.Cls();
            LegacyGraphics.TileImage(copy, 1, 0, frame: 0);
            Assert.Equal((byte)0, LegacyGraphics.ReadPixelForTesting(0, 0).R);
            Assert.Equal((byte)200, LegacyGraphics.ReadPixelForTesting(0, 0).B);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(1, 0).R);

            LegacyGraphics.ClsColor(0, 0, 200);
            LegacyGraphics.Cls();
            LegacyGraphics.TileBlock(copy, 1, 0, frame: 0);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).R);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).B);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(1, 0).R);

            // GrabImage copies from the current buffer with handle and applies the destination image mask.
            grabbed = LegacyGraphics.CreateImage(2, 2);
            LegacyGraphics.HandleImage(grabbed, 1, 0);
            LegacyGraphics.MaskImage(grabbed, 255, 0, 255);
            LegacyGraphics.GrabImage(grabbed, 1, 0);
            LegacyGraphics.ClsColor(0, 128, 0);
            LegacyGraphics.Cls();
            LegacyGraphics.DrawImage(grabbed, 6, 6);
            Assert.Equal((byte)128, LegacyGraphics.ReadPixelForTesting(5, 6).G);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(6, 6).R);

            // Freeing the original does not affect the copy's frames.
            LegacyGraphics.FreeImage(source);
            source = 0;
            LegacyGraphics.ClsColor(0, 0, 0);
            LegacyGraphics.Cls();
            LegacyGraphics.DrawBlock(copy, 1, 0, frame: 1);
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(0, 0).B);
        }
        finally
        {
            if (grabbed != 0) LegacyGraphics.FreeImage(grabbed);
            if (copy != 0) LegacyGraphics.FreeImage(copy);
            if (source != 0) LegacyGraphics.FreeImage(source);
            LegacyGraphics.EndGraphics();
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    private static void AssertContract(string methodName, Type returnType,
        (Type ParameterType, bool HasDefault, object? DefaultValue)[] expectedParameters)
    {
        var method = typeof(LegacyGraphics).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        Assert.Equal(returnType, method.ReturnType);
        var parameters = method.GetParameters();
        Assert.Equal(expectedParameters.Length, parameters.Length);
        for (var i = 0; i < expectedParameters.Length; i++)
        {
            Assert.Equal(expectedParameters[i].ParameterType, parameters[i].ParameterType);
            Assert.Equal(expectedParameters[i].HasDefault, parameters[i].HasDefaultValue);
            if (expectedParameters[i].HasDefault)
                Assert.Equal(expectedParameters[i].DefaultValue, parameters[i].DefaultValue);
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

    private sealed class WindowsImageOperationsSmokeFactAttribute : FactAttribute
    {
        public WindowsImageOperationsSmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real image operations smoke test.";
        }
    }
}
