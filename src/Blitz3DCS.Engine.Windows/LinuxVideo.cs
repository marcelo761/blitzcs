#if BLITZ_VULKAN
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Blitz3DCS.Runtime;

namespace Blitz3DCS.Engine.Windows;

/// <summary>Streams constant-rate frames into the same RGBA upload path used by the image API.</summary>
internal sealed class LinuxVideo : IMovieVideo
{
    private readonly string path;
    private readonly double ticksPerFrame;
    private Process? decoder;
    private int frame = -1;
    public int Width { get; }
    public int Height { get; }
    public long Duration100ns { get; }
    public long FrameTimestamp100ns => (long)(Math.Max(0, frame) * ticksPerFrame);
    public byte[] RgbaFrame { get; }

    private static Process Start(string tool, params string[] args)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException($"Could not start {tool}");
    }

    public LinuxVideo(string file)
    {
        path = Path.GetFullPath(LegacyFiles.AssetPath(file));
        if (!File.Exists(path)) throw new FileNotFoundException("Movie not found", path);
        using var probe = Start("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=width,height,avg_frame_rate,duration", "-of", "json", path);
        var info = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0) throw new IOException($"Cannot read {path}");
        using var json = JsonDocument.Parse(info);
        var streams = json.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() == 0) throw new IOException("No movie track");
        var track = streams[0];
        Width = track.GetProperty("width").GetInt32();
        Height = track.GetProperty("height").GetInt32();
        var rate = track.GetProperty("avg_frame_rate").GetString()!.Split('/');
        ticksPerFrame = 1e7 * double.Parse(rate[1], CultureInfo.InvariantCulture) / double.Parse(rate[0], CultureInfo.InvariantCulture);
        if (!double.IsFinite(ticksPerFrame) || ticksPerFrame <= 0 || Width is <= 0 or > 8192 || Height is <= 0 or > 8192)
            throw new IOException("Invalid movie dimensions or frame rate");
        if (track.TryGetProperty("duration", out var duration))
            Duration100ns = (long)(1e7 * double.Parse(duration.GetString()!, CultureInfo.InvariantCulture));
        RgbaFrame = new byte[checked(Width * Height * 4)];
    }

    public bool DecodeAt(long targetTime100ns)
    {
        var target = (int)(targetTime100ns / ticksPerFrame);
        if (target <= frame) return false;
        decoder ??= Start("ffmpeg", "-nostdin", "-loglevel", "error", "-threads", "2", "-i", path,
            "-an", "-pix_fmt", "rgba", "-f", "rawvideo", "pipe:1");
        try
        {
            while (frame < target)
            {
                decoder.StandardOutput.BaseStream.ReadExactly(RgbaFrame);
                frame++;
            }
            return true;
        }
        catch (EndOfStreamException) { return false; }
    }

    public void SeekToStart() { Dispose(); frame = -1; }
    public void Dispose()
    {
        if (decoder is null) return;
        if (!decoder.HasExited) decoder.Kill();
        decoder.WaitForExit();
        decoder.Dispose();
        decoder = null;
    }
}
#endif
