using System.Buffers.Binary;
using System.IO.Compression;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

/// <summary>
/// Blitz3D's ddUtil::loadSurface: with the alpha flag (2) and no mask flag (4), an image that has no alpha channel
/// gets alpha = (R + G + B) / 3, and its colour turns white unless the colour flag (1) is also set. An image with an
/// alpha channel keeps it. The file type comes from the content, so the extension plays no part.
/// </summary>
public sealed class TextureAlphaFromColourTests
{
    [Fact]
    public void DecodeImage_reports_whether_the_source_has_an_alpha_channel()
    {
        using (var png = OpenFixture("tiny.png")) Assert.True(LegacyGraphics.DecodeImage(png).HasAlpha);
        using (var jpg = OpenFixture("tiny.jpg")) Assert.False(LegacyGraphics.DecodeImage(jpg).HasAlpha);
        using (var rgb = new MemoryStream(CreatePng(2, 1, colorType: 2, [10, 20, 30, 40, 50, 60])))
            Assert.False(LegacyGraphics.DecodeImage(rgb).HasAlpha);
        using (var rgba = new MemoryStream(CreatePng(1, 1, colorType: 6, [10, 20, 30, 255])))
            Assert.True(LegacyGraphics.DecodeImage(rgba).HasAlpha);
    }

    [Fact]
    public void Alpha_is_the_average_of_the_colour_channels()
    {
        byte[] pixels = [0, 0, 0, 255, 30, 60, 90, 255, 255, 255, 255, 255, 1, 1, 2, 255];
        LegacyGraphics.BuildTextureAlpha(pixels, whiten: false);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 30, 60, 90, 60, 255, 255, 255, 255, 1, 1, 2, 1 }, pixels);
    }

    [Fact]
    public void Whitened_alpha_keeps_the_average_and_turns_the_colour_white()
    {
        byte[] pixels = [30, 60, 90, 255];
        LegacyGraphics.BuildTextureAlpha(pixels, whiten: true);
        Assert.Equal(new byte[] { 255, 255, 255, 60 }, pixels);
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".jpeg")]
    [InlineData(".png")]
    public void Rgb_png_loaded_with_the_alpha_flag_gets_alpha_from_colour_whatever_its_extension(string extension)
    {
        var path = TempPath(extension);
        try
        {
            File.WriteAllBytes(path, CreatePng(2, 1, colorType: 2, [0, 0, 0, 30, 60, 90]));

            var image = LegacyGraphics.PrepareTexturePixels(path, 1 | 2);

            Assert.Equal(new byte[] { 0, 0, 0, 0, 30, 60, 90, 60 }, image.Rgba8);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Alpha_flag_without_colour_flag_whitens_an_image_without_alpha()
    {
        var path = TempPath(".png");
        try
        {
            File.WriteAllBytes(path, CreatePng(1, 1, colorType: 2, [30, 60, 90]));

            Assert.Equal(new byte[] { 255, 255, 255, 60 }, LegacyGraphics.PrepareTexturePixels(path, 2).Rgba8);
            // The same file without the alpha flag is a different cache entry and stays untouched.
            Assert.Equal(new byte[] { 30, 60, 90, 255 }, LegacyGraphics.PrepareTexturePixels(path, 1).Rgba8);
            Assert.Equal(new byte[] { 30, 60, 90, 60 }, LegacyGraphics.PrepareTexturePixels(path, 1 | 2).Rgba8);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Png_with_its_own_alpha_channel_keeps_it_under_the_alpha_flag_even_with_a_jpg_name()
    {
        var path = TempPath(".jpg");
        try
        {
            File.WriteAllBytes(path, CreatePng(2, 1, colorType: 6, [0, 0, 0, 200, 30, 60, 90, 17]));

            Assert.Equal(new byte[] { 0, 0, 0, 200, 30, 60, 90, 17 }, LegacyGraphics.PrepareTexturePixels(path, 1 | 2).Rgba8);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Mask_flag_takes_precedence_over_alpha_from_colour()
    {
        var path = TempPath(".png");
        try
        {
            File.WriteAllBytes(path, CreatePng(2, 1, colorType: 2, [0, 0, 0, 30, 60, 90]));

            Assert.Equal(new byte[] { 0, 0, 0, 0, 30, 60, 90, 255 }, LegacyGraphics.PrepareTexturePixels(path, 1 | 2 | 4).Rgba8);
        }
        finally { File.Delete(path); }
    }

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"blitzcs-texalpha-{Guid.NewGuid():N}{extension}");

    /// <summary>Builds an 8-bit PNG (colour type 2 = RGB, 6 = RGBA) with filter 0 on every row.</summary>
    internal static byte[] CreatePng(int width, int height, int colorType, byte[] pixels)
    {
        var channels = colorType == 6 ? 4 : 3;
        Assert.Equal(width * height * channels, pixels.Length);
        using var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            raw.Write(pixels, y * width * channels, width * channels);
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zlib);

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = (byte)colorType;
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        var typeAndData = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(typeAndData, 0);
        data.CopyTo(typeAndData, 4);
        output.Write(typeAndData);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32(typeAndData));
        output.Write(word);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static Stream OpenFixture(string file)
    {
        var assembly = typeof(TextureAlphaFromColourTests).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        return assembly.GetManifestResourceStream(name)!;
    }
}
