using System.Buffers.Binary;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// A movie whose decoder is unavailable: ffmpeg is missing on Linux, or Media Foundation on a
/// Windows N edition. It reports the size and duration from the AVI main header and never
/// produces a frame, so a game that sizes an image from the movie keeps running with a black
/// picture instead of failing on CreateImage(0, 0).
/// </summary>
internal sealed class AviHeaderVideo : IMovieVideo
{
    private AviHeaderVideo(int width, int height, long duration100ns)
    {
        Width = width;
        Height = height;
        Duration100ns = duration100ns;
        RgbaFrame = new byte[checked(width * height * 4)];
    }

    public int Width { get; }
    public int Height { get; }
    public long Duration100ns { get; }
    public byte[] RgbaFrame { get; }
    public long FrameTimestamp100ns => -1;
    public bool DecodeAt(long targetTime100ns) => false;
    public void SeekToStart() { }
    public void Dispose() { }

    /// <summary>Reads a RIFF AVI header, or returns null when the file is missing or not an AVI.</summary>
    internal static AviHeaderVideo? TryOpen(string path)
    {
        byte[] header;
        try
        {
            using var stream = File.OpenRead(path);
            header = new byte[Math.Min(stream.Length, 64 * 1024)];
            stream.ReadExactly(header);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        if (header.Length < 12 || !header.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !header.AsSpan(8, 4).SequenceEqual("AVI "u8))
            return null;
        int avih = header.AsSpan().IndexOf("avih"u8);
        if (avih < 0 || avih + 8 + 40 > header.Length) return null;
        var data = header.AsSpan(avih + 8);
        uint microsecondsPerFrame = BinaryPrimitives.ReadUInt32LittleEndian(data);
        uint frames = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[32..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(data[36..]);
        if (width is <= 0 or > 8192 || height is <= 0 or > 8192) return null;
        return new AviHeaderVideo(width, height, (long)frames * microsecondsPerFrame * 10);
    }
}
