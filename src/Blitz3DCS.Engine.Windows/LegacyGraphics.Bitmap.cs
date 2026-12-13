using Blitz3DCS.Runtime;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    public static int SaveImage(int image, string file, int frame = 0) => SaveBuffer(ImageBuffer(image, frame), file);

    public static int SaveBuffer(int buffer, string file)
    {
        CheckThreadIfStarted();
        var source = GetBuffer(ResolveBufferHandle(buffer));
        var pixels = source.LockedPixels ?? RequireRenderer().ReadTexturePixels(source.Frame?.Resource);
        try
        {
            using var stream = File.Create(LegacyFiles.AssetPath(file));
            WriteBitmap(stream, source.Width, source.Height, pixels);
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return 0; }
    }

    public static int LoadBuffer(int buffer, string file)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(buffer));
        DecodedImage decoded;
        try
        {
            using var stream = File.OpenRead(LegacyFiles.AssetPath(file));
            decoded = DecodeImage(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return 0;
        }

        var pixels = decoded.Width == target.Width && decoded.Height == target.Height
            ? decoded.Rgba8
            : ResizePixels(decoded.Rgba8, decoded.Width, decoded.Height, target.Width, target.Height);
        if (target.LockedPixels is { } locked) pixels.CopyTo(locked, 0);
        else RequireRenderer().UpdateTexturePixels(target.Frame?.Resource, 0, 0, target.Width, target.Height, pixels);
        return 1;
    }

    // Windows BITMAPINFOHEADER with bottom-up BGR rows padded to four bytes.
    internal static void WriteBitmap(Stream stream, int width, int height, byte[] pixels)
    {
        ValidatePixelBuffer(pixels, width, height);
        int stride = checked(width * 3 + 3) & ~3;
        int size = checked(stride * height);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0x4D42);
        writer.Write(checked(54 + size));
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(width);
        writer.Write(height);
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        writer.Write(0);
        writer.Write(size);
        for (var i = 0; i < 4; i++) writer.Write(0);
        var row = new byte[stride];
        for (var y = height - 1; y >= 0; y--)
        {
            var offset = y * width * 4;
            for (var x = 0; x < width; x++, offset += 4)
            {
                row[x * 3] = pixels[offset + 2];
                row[x * 3 + 1] = pixels[offset + 1];
                row[x * 3 + 2] = pixels[offset];
            }
            writer.Write(row);
        }
    }
}
