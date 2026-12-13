using System.Reflection;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsImageCollisionsTests
{
    [Theory]
    [InlineData(nameof(LegacyGraphics.ImagesOverlap), 6)]
    [InlineData(nameof(LegacyGraphics.ImagesCollide), 8)]
    [InlineData(nameof(LegacyGraphics.RectsOverlap), 8)]
    [InlineData(nameof(LegacyGraphics.ImageRectOverlap), 7)]
    [InlineData(nameof(LegacyGraphics.ImageRectCollide), 8)]
    public void Public_contracts_match_blitz3d_profile_signatures(string methodName, int expectedParameterCount)
    {
        var method = typeof(LegacyGraphics).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        Assert.Equal(typeof(int), method.ReturnType);

        var parameters = method.GetParameters();
        Assert.Equal(expectedParameterCount, parameters.Length);
        Assert.All(parameters, parameter =>
        {
            Assert.Equal(typeof(int), parameter.ParameterType);
            Assert.False(parameter.HasDefaultValue);
        });
    }

    [Theory]
    [InlineData(0, 0, 4, 4, 3, 3, 4, 4, 1)]
    [InlineData(0, 0, 4, 4, 1, 1, 2, 2, 1)]
    [InlineData(-10, -10, 5, 5, -6, -6, 3, 3, 1)]
    [InlineData(0, 0, 4, 4, 4, 0, 4, 4, 0)]
    [InlineData(0, 0, 4, 4, 0, 4, 4, 4, 0)]
    [InlineData(0, 0, 4, 4, -4, 0, 4, 4, 0)]
    [InlineData(0, 0, 4, 4, 0, -4, 4, 4, 0)]
    [InlineData(0, 0, 10, 10, 5, 5, 0, 5, 0)]
    [InlineData(0, 0, 10, 10, 5, 5, 5, 0, 0)]
    [InlineData(5, 5, 0, 5, 0, 0, 10, 10, 0)]
    [InlineData(0, 0, 10, 10, 5, 5, -3, 5, 0)]
    [InlineData(0, 0, 10, -2, 0, 0, 10, 10, 0)]
    [InlineData(int.MaxValue - 2, 0, 5, 4, int.MaxValue - 1, 1, 4, 4, 1)]
    [InlineData(int.MaxValue - 5, 0, 5, 4, int.MaxValue, 0, 5, 4, 0)]
    [InlineData(int.MinValue, 0, 5, 4, int.MinValue + 4, 0, 5, 4, 1)]
    [InlineData(int.MinValue, 0, 5, 4, int.MinValue + 5, 0, 5, 4, 0)]
    public void RectsOverlap_handles_overlap_touching_edges_degenerate_sizes_and_overflow(
        int x1, int y1, int width1, int height1, int x2, int y2, int width2, int height2, int expected)
    {
        Assert.Equal(expected, LegacyGraphics.RectsOverlap(x1, y1, width1, height1, x2, y2, width2, height2));
    }

    [Fact]
    public void ImagesOverlap_respects_handles_and_validates_image_handles()
    {
        WithCleanState(() =>
        {
            LegacyGraphics.ImageCollisionPixelReaderForTesting = (_, _) =>
                throw new InvalidOperationException("ImagesOverlap must not read image pixels.");

            var first = LegacyGraphics.RegisterImageForTesting(920_001, 4, 4, 1);
            var second = LegacyGraphics.RegisterImageForTesting(920_002, 4, 4, 1);

            Assert.Equal(0, LegacyGraphics.ImagesOverlap(first, 10, 10, second, 14, 10));
            Assert.Equal(1, LegacyGraphics.ImagesOverlap(first, 10, 10, second, 13, 13));

            LegacyGraphics.HandleImage(first, 2, 1);
            LegacyGraphics.MidHandle(second);
            Assert.Equal(1, LegacyGraphics.ImagesOverlap(first, 10, 10, second, 13, 13));
            Assert.Equal(0, LegacyGraphics.ImagesOverlap(first, 10, 10, second, 14, 13));

            LegacyGraphics.HandleImage(first, -3, 0);
            Assert.Equal(1, LegacyGraphics.ImagesOverlap(first, 10, 10, second, 14, 13));

            LegacyGraphics.FreeImage(second);
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesOverlap(0, 0, 0, first, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesOverlap(first, 0, 0, second, 0, 0));
        });
    }

    [Fact]
    public void ImageRectCollide_respects_alpha_handles_clipping_and_frame_selection()
    {
        WithCleanState(() =>
        {
            var image = LegacyGraphics.RegisterImageForTesting(920_010, 4, 3, 2);
            var frame0 = CreateTransparentPixels(4, 3);
            SetPixel(frame0, 4, 0, 0, 255, 0, 0, 0);
            SetPixel(frame0, 4, 1, 1, 0, 0, 0, 255);
            SetPixel(frame0, 4, 3, 2, 10, 20, 30, 1);

            var frame1 = CreateTransparentPixels(4, 3);
            SetPixel(frame1, 4, 2, 0, 0, 255, 0, 128);

            var reads = 0;
            LegacyGraphics.ImageCollisionPixelReaderForTesting = (handle, frame) =>
            {
                Assert.Equal(image, handle);
                reads++;
                return frame == 0 ? frame0 : frame1;
            };

            // Transparent pixel with non-zero RGB overlaps bounds but does not collide.
            Assert.Equal(1, LegacyGraphics.ImageRectOverlap(image, 10, 20, 10, 20, 1, 1));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 10, 20, 1, 1));

            // Opaque black and minimal non-zero alpha both collide.
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 11, 21, 1, 1));
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 13, 22, 1, 1));

            // Clipping on left/top and right/bottom edges checks only the intersected pixels.
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 8, 18, 3, 3));
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 8, 18, 4, 4));
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 13, 22, 10, 10));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 12, 20, 5, 2));

            // Frame selection tests the requested frame independently.
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 1, 12, 20, 5, 2));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 1, 11, 21, 1, 1));

            // Custom handle and MidHandle shift image pixel coordinates in screen space.
            LegacyGraphics.HandleImage(image, 1, 1);
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 10, 20, 1, 1));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 11, 21, 1, 1));

            LegacyGraphics.MidHandle(image);
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 10, 20, 1, 10, 19, 1, 1));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 1, 10, 20, 1, 1));

            // Disjoint or degenerate rectangles short-circuit without reading pixels.
            reads = 0;
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 100, 100, 5, 5));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 10, 20, 0, 5));
            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 10, 20, 0, 10, 20, 5, -1));
            Assert.Equal(0, reads);

            // Handle and frame validation occur even when the rectangle does not overlap.
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageRectCollide(0, 0, 0, 0, 100, 100, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageRectCollide(image, 0, 0, -1, 100, 100, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImageRectCollide(image, 0, 0, 2, 100, 100, 0, 0));
        });
    }

    [Fact]
    public void ImageRectCollide_respects_color_key_masking()
    {
        WithCleanState(() =>
        {
            var image = LegacyGraphics.RegisterImageForTesting(920_011, 2, 1, 1);
            byte[] pixels = [255, 255, 0, 255, 0, 0, 0, 255];
            LegacyGraphics.MaskPixels(pixels, 255, 255, 0);
            LegacyGraphics.ImageCollisionPixelReaderForTesting = (_, _) => pixels;

            Assert.Equal(0, LegacyGraphics.ImageRectCollide(image, 0, 0, 0, 0, 0, 1, 1));
            Assert.Equal(1, LegacyGraphics.ImageRectCollide(image, 0, 0, 0, 1, 0, 1, 1));
        });
    }

    [Fact]
    public void ImagesCollide_respects_alpha_handles_clipping_and_frame_selection()
    {
        WithCleanState(() =>
        {
            var first = LegacyGraphics.RegisterImageForTesting(920_020, 4, 3, 2);
            var second = LegacyGraphics.RegisterImageForTesting(920_021, 3, 3, 2);

            var firstFrame0 = CreateTransparentPixels(4, 3);
            SetPixel(firstFrame0, 4, 0, 0, 255, 0, 0, 0);
            SetPixel(firstFrame0, 4, 1, 1, 255, 255, 255, 255);
            SetPixel(firstFrame0, 4, 3, 2, 255, 255, 255, 255);

            var firstFrame1 = CreateTransparentPixels(4, 3);
            SetPixel(firstFrame1, 4, 0, 2, 0, 0, 0, 128);

            var secondFrame0 = CreateTransparentPixels(3, 3);
            SetPixel(secondFrame0, 3, 0, 0, 0, 255, 0, 255);
            SetPixel(secondFrame0, 3, 1, 1, 0, 0, 255, 0);

            var secondFrame1 = CreateTransparentPixels(3, 3);
            SetPixel(secondFrame1, 3, 2, 1, 255, 0, 255, 1);

            var reads = 0;
            LegacyGraphics.ImageCollisionPixelReaderForTesting = (handle, frame) =>
            {
                reads++;
                if (handle == first) return frame == 0 ? firstFrame0 : firstFrame1;
                if (handle == second) return frame == 0 ? secondFrame0 : secondFrame1;
                throw new InvalidOperationException($"Unexpected handle {handle}.");
            };

            // Bounding boxes overlap, but no solid pixels coincide.
            Assert.Equal(1, LegacyGraphics.ImagesOverlap(first, 0, 0, second, 0, 0));
            Assert.Equal(0, LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 0, 0, 0));

            // Shifting aligns solid pixels and clips correctly on all edges.
            Assert.Equal(1, LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 1, 1, 0));
            Assert.Equal(1, LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 3, 2, 0));
            Assert.Equal(0, LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, -2, 1, 1));
            Assert.Equal(1, LegacyGraphics.ImagesCollide(first, 0, 0, 1, second, -2, 1, 1));

            // Handles on both images align pixels in screen space.
            LegacyGraphics.HandleImage(first, 1, 1);
            LegacyGraphics.MidHandle(second);
            Assert.Equal(1, LegacyGraphics.ImagesCollide(first, 10, 10, 0, second, 11, 11, 0));
            Assert.Equal(0, LegacyGraphics.ImagesCollide(first, 10, 10, 0, second, 12, 11, 0));

            // Non-overlapping bounding boxes avoid reading pixels.
            reads = 0;
            Assert.Equal(0, LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 50, 50, 0));
            Assert.Equal(0, reads);

            // Handle and frame validation occur even when bounding boxes are disjoint.
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(0, 0, 0, 0, second, 50, 50, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(first, 0, 0, 0, 0, 50, 50, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(first, 0, 0, -1, second, 50, 50, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(first, 0, 0, 2, second, 50, 50, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 50, 50, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyGraphics.ImagesCollide(first, 0, 0, 0, second, 50, 50, 2));
        });
    }

    [Fact]
    public void ImagesCollide_supports_same_image_with_same_and_distinct_frames()
    {
        WithCleanState(() =>
        {
            var image = LegacyGraphics.RegisterImageForTesting(920_030, 3, 1, 2);
            var frame0 = CreateTransparentPixels(3, 1);
            SetPixel(frame0, 3, 1, 0, 255, 255, 255, 255);

            var frame1 = CreateTransparentPixels(3, 1);
            SetPixel(frame1, 3, 0, 0, 255, 255, 255, 255);

            var reads = 0;
            LegacyGraphics.ImageCollisionPixelReaderForTesting = (_, frame) =>
            {
                reads++;
                return frame == 0 ? frame0 : frame1;
            };

            Assert.Equal(0, LegacyGraphics.ImagesCollide(image, 0, 0, 0, image, 1, 0, 0));
            Assert.Equal(1, reads);

            reads = 0;
            Assert.Equal(1, LegacyGraphics.ImagesCollide(image, 0, 0, 0, image, 0, 0, 0));
            Assert.Equal(1, reads);

            reads = 0;
            Assert.Equal(1, LegacyGraphics.ImagesCollide(image, 0, 0, 0, image, 1, 0, 1));
            Assert.Equal(2, reads);

            reads = 0;
            Assert.Equal(0, LegacyGraphics.ImagesCollide(image, 0, 0, 0, image, 0, 0, 1));
            Assert.Equal(2, reads);
        });
    }

    [Fact]
    public void Pure_pixel_helpers_handle_extreme_coordinates_and_validate_buffer_length()
    {
        var pixels = CreateTransparentPixels(2, 2);
        SetPixel(pixels, 2, 1, 1, 255, 255, 255, 255);

        Assert.True(LegacyGraphics.PixelsOverlapRect(
            pixels, 2, 2, 0, 0, int.MaxValue - 1, int.MaxValue - 1,
            int.MaxValue, int.MaxValue, 4, 4));
        Assert.False(LegacyGraphics.PixelsOverlapRect(
            pixels, 2, 2, 0, 0, int.MaxValue - 1, int.MaxValue - 1,
            int.MaxValue - 1, int.MaxValue - 1, 1, 1));

        Assert.True(LegacyGraphics.PixelsCollide(
            pixels, 2, 2, 0, 0, int.MinValue, int.MinValue,
            pixels, 2, 2, 0, 0, int.MinValue, int.MinValue));
        Assert.False(LegacyGraphics.PixelsCollide(
            pixels, 2, 2, 0, 0, int.MinValue, int.MinValue,
            pixels, 2, 2, 0, 0, int.MinValue + 1, int.MinValue));

        Assert.Throws<ArgumentException>(() => LegacyGraphics.PixelsOverlapRect(
            new byte[3], 2, 2, 0, 0, 0, 0, 0, 0, 2, 2));
        Assert.Throws<ArgumentException>(() => LegacyGraphics.PixelsCollide(
            pixels, 2, 2, 0, 0, 0, 0,
            new byte[3], 2, 2, 0, 0, 0, 0));
    }

    private static void WithCleanState(Action action)
    {
        var previousReader = LegacyGraphics.ImageCollisionPixelReaderForTesting;
        LegacyGraphics.ResetForTests();
        try
        {
            action();
        }
        finally
        {
            LegacyGraphics.ImageCollisionPixelReaderForTesting = previousReader;
            LegacyGraphics.ResetForTests();
        }
    }

    private static byte[] CreateTransparentPixels(int width, int height) => new byte[width * height * 4];

    private static void SetPixel(byte[] rgba, int width, int x, int y, byte r, byte g, byte b, byte a)
    {
        var offset = (y * width + x) * 4;
        rgba[offset] = r;
        rgba[offset + 1] = g;
        rgba[offset + 2] = b;
        rgba[offset + 3] = a;
    }
}
