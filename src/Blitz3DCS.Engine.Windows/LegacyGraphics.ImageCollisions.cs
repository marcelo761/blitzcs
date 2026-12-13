namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    internal static Func<int, int, byte[]>? ImageCollisionPixelReaderForTesting;

    /// <summary>Tests whether two screen-space rectangles overlap.</summary>
    public static int RectsOverlap(int x1, int y1, int width1, int height1, int x2, int y2, int width2, int height2) =>
        TryIntersectRectangles(x1, y1, width1, height1, x2, y2, width2, height2, out _, out _, out _, out _) ? 1 : 0;

    /// <summary>Tests whether the handle-adjusted bounding boxes of two images overlap.</summary>
    public static int ImagesOverlap(int image1, int x1, int y1, int image2, int x2, int y2)
    {
        var first = GetImage(image1);
        var second = GetImage(image2);
        return TryIntersectRectangles(
            (long)x1 - first.HandleX, (long)y1 - first.HandleY, first.Width, first.Height,
            (long)x2 - second.HandleX, (long)y2 - second.HandleY, second.Width, second.Height,
            out _, out _, out _, out _) ? 1 : 0;
    }

    /// <summary>Tests whether any non-transparent pixel of an image frame overlaps a screen-space rectangle.</summary>
    public static int ImageRectCollide(int image, int x, int y, int frame, int rectangleX, int rectangleY, int rectangleWidth, int rectangleHeight)
    {
        var state = GetImage(image);
        ValidateImageFrame(state, frame, nameof(frame));

        var imageLeft = (long)x - state.HandleX;
        var imageTop = (long)y - state.HandleY;
        if (!TryIntersectRectangles(
                imageLeft, imageTop, state.Width, state.Height,
                rectangleX, rectangleY, rectangleWidth, rectangleHeight,
                out var left, out var top, out var right, out var bottom))
            return 0;

        var pixels = ReadImageFramePixels(image, state, frame);
        return PixelsHitRegion(
            pixels, state.Width,
            checked((int)(left - imageLeft)), checked((int)(top - imageTop)),
            checked((int)(right - left)), checked((int)(bottom - top))) ? 1 : 0;
    }

    /// <summary>Tests whether any non-transparent pixels of two image frames collide in screen space.</summary>
    public static int ImagesCollide(int image1, int x1, int y1, int frame1, int image2, int x2, int y2, int frame2)
    {
        var first = GetImage(image1);
        ValidateImageFrame(first, frame1, nameof(frame1));
        var second = GetImage(image2);
        ValidateImageFrame(second, frame2, nameof(frame2));

        var left1 = (long)x1 - first.HandleX;
        var top1 = (long)y1 - first.HandleY;
        var left2 = (long)x2 - second.HandleX;
        var top2 = (long)y2 - second.HandleY;
        if (!TryIntersectRectangles(
                left1, top1, first.Width, first.Height,
                left2, top2, second.Width, second.Height,
                out var left, out var top, out var right, out var bottom))
            return 0;

        var firstPixels = ReadImageFramePixels(image1, first, frame1);
        var secondPixels = image1 == image2 && frame1 == frame2
            ? firstPixels
            : ReadImageFramePixels(image2, second, frame2);

        return PixelsCollideRegion(
            firstPixels, first.Width,
            checked((int)(left - left1)), checked((int)(top - top1)),
            secondPixels, second.Width,
            checked((int)(left - left2)), checked((int)(top - top2)),
            checked((int)(right - left)), checked((int)(bottom - top))) ? 1 : 0;
    }

    internal static bool PixelsOverlapRect(
        ReadOnlySpan<byte> rgba, int width, int height, int handleX, int handleY, int x, int y,
        int rectangleX, int rectangleY, int rectangleWidth, int rectangleHeight)
    {
        ValidatePixelSpan(rgba, width, height, nameof(rgba));
        var imageLeft = (long)x - handleX;
        var imageTop = (long)y - handleY;
        if (!TryIntersectRectangles(
                imageLeft, imageTop, width, height,
                rectangleX, rectangleY, rectangleWidth, rectangleHeight,
                out var left, out var top, out var right, out var bottom))
            return false;

        return PixelsHitRegion(
            rgba, width,
            checked((int)(left - imageLeft)), checked((int)(top - imageTop)),
            checked((int)(right - left)), checked((int)(bottom - top)));
    }

    internal static bool PixelsCollide(
        ReadOnlySpan<byte> rgba1, int width1, int height1, int handleX1, int handleY1, int x1, int y1,
        ReadOnlySpan<byte> rgba2, int width2, int height2, int handleX2, int handleY2, int x2, int y2)
    {
        ValidatePixelSpan(rgba1, width1, height1, nameof(rgba1));
        ValidatePixelSpan(rgba2, width2, height2, nameof(rgba2));
        var left1 = (long)x1 - handleX1;
        var top1 = (long)y1 - handleY1;
        var left2 = (long)x2 - handleX2;
        var top2 = (long)y2 - handleY2;
        if (!TryIntersectRectangles(
                left1, top1, width1, height1,
                left2, top2, width2, height2,
                out var left, out var top, out var right, out var bottom))
            return false;

        return PixelsCollideRegion(
            rgba1, width1,
            checked((int)(left - left1)), checked((int)(top - top1)),
            rgba2, width2,
            checked((int)(left - left2)), checked((int)(top - top2)),
            checked((int)(right - left)), checked((int)(bottom - top)));
    }

    private static void ValidateImageFrame(ImageState state, int frame, string paramName)
    {
        if ((uint)frame >= (uint)state.Frames)
            throw new ArgumentOutOfRangeException(paramName, frame, $"Image frame must be from 0 through {state.Frames - 1}.");
    }

    private static void ValidatePixelSpan(ReadOnlySpan<byte> rgba, int width, int height, string paramName)
    {
        ValidateImageDimensions(width, height);
        if (rgba.Length != checked(width * height * 4))
            throw new ArgumentException("Pixel buffer dimensions do not match RGBA data.", paramName);
    }

    private static byte[] ReadImageFramePixels(int image, ImageState state, int frame)
    {
        if (ImageCollisionPixelReaderForTesting is { } reader)
        {
            var testPixels = reader(image, frame);
            ValidatePixelBuffer(testPixels, state.Width, state.Height);
            return testPixels;
        }

        UpdateMovieImage(image);
        CheckThreadIfStarted();
        var rep = GetTexture(state.Texture);
        var textureFrame = rep.Frames[ValidateFrame(rep, frame)];
        byte[] pixels;
        if (TextureBuffers.TryGetValue(textureFrame.BufferHandle, out var buffer) && buffer.LockedPixels is { } locked)
            pixels = locked;
        else
            pixels = RequireRenderer().ReadTexturePixels(textureFrame.Resource);

        ValidatePixelBuffer(pixels, state.Width, state.Height);
        return pixels;
    }

    private static bool TryIntersectRectangles(
        long x1, long y1, long width1, long height1,
        long x2, long y2, long width2, long height2,
        out long left, out long top, out long right, out long bottom)
    {
        if (width1 <= 0 || height1 <= 0 || width2 <= 0 || height2 <= 0)
        {
            left = top = right = bottom = 0;
            return false;
        }

        left = Math.Max(x1, x2);
        top = Math.Max(y1, y2);
        right = Math.Min(x1 + width1, x2 + width2);
        bottom = Math.Min(y1 + height1, y2 + height2);
        return left < right && top < bottom;
    }

    private static bool PixelsHitRegion(
        ReadOnlySpan<byte> rgba, int width, int startX, int startY, int regionWidth, int regionHeight)
    {
        var stride = checked(width * 4);
        for (var dy = 0; dy < regionHeight; dy++)
        {
            var alphaOffset = (startY + dy) * stride + startX * 4 + 3;
            for (var dx = 0; dx < regionWidth; dx++, alphaOffset += 4)
            {
                if (rgba[alphaOffset] != 0) return true;
            }
        }
        return false;
    }

    private static bool PixelsCollideRegion(
        ReadOnlySpan<byte> rgba1, int width1, int startX1, int startY1,
        ReadOnlySpan<byte> rgba2, int width2, int startX2, int startY2,
        int regionWidth, int regionHeight)
    {
        var stride1 = checked(width1 * 4);
        var stride2 = checked(width2 * 4);
        for (var dy = 0; dy < regionHeight; dy++)
        {
            var alphaOffset1 = (startY1 + dy) * stride1 + startX1 * 4 + 3;
            var alphaOffset2 = (startY2 + dy) * stride2 + startX2 * 4 + 3;
            for (var dx = 0; dx < regionWidth; dx++, alphaOffset1 += 4, alphaOffset2 += 4)
            {
                if (rgba1[alphaOffset1] != 0 && rgba2[alphaOffset2] != 0) return true;
            }
        }
        return false;
    }
}
