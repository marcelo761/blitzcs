using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

public sealed class LegacyMovieBindingTests
{
    [Fact]
    public void Movie_bindings_open_metadata_play_stop_and_release_decoder()
    {
        var factory = LegacyGraphics.MovieVideoFactory;
        var video = new TestVideo();
        try
        {
            LegacyGraphics.MovieVideoFactory = _ => video;
            Assert.Equal(1, LegacyGraphics.BlitzMovie_Open("fixture.avi"));
            Assert.Equal(2, LegacyGraphics.BlitzMovie_GetWidth());
            Assert.Equal(1, LegacyGraphics.BlitzMovie_GetHeight());
            Assert.Equal(1, LegacyGraphics.BlitzMovie_Play());
            Assert.Equal(1, LegacyGraphics.BlitzMovie_Stop());
            LegacyGraphics.BlitzMovie_Close();
            Assert.True(video.Disposed);
            Assert.Equal(0, LegacyGraphics.BlitzMovie_Play());
            Assert.Equal(0, LegacyGraphics.BlitzMovie_GetWidth());
        }
        finally { LegacyGraphics.BlitzMovie_Close(); LegacyGraphics.MovieVideoFactory = factory; }
    }

    [Fact]
    public void Default_decoder_draws_the_picture_of_an_xvid_avi_on_windows()
    {
        // SCP: Containment Breach ships XVID (MPEG-4 Part 2) AVIs; both renderers decode them with Media Foundation.
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1") return;
        var path = Path.Combine(Path.GetTempPath(), $"blitzcs-xvid-{Guid.NewGuid():N}.avi");
        using (var resource = typeof(LegacyMovieBindingTests).Assembly.GetManifestResourceStream(
            "Blitz3DCS.Engine.Windows.Tests.Fixtures.tiny-xvid.avi")!)
        using (var file = File.Create(path))
            resource.CopyTo(file);
        try
        {
            using var video = LegacyGraphics.MovieVideoFactory(path);
            Assert.Equal((32, 32), (video.Width, video.Height));
            Assert.True(video.DecodeAt(0));
            var center = (16 * 32 + 16) * 4;
            // Encoded as 0xE02010; YUV 4:2:0 conversion leaves a small error.
            Assert.InRange(video.RgbaFrame[center], 0xE0 - 24, 0xE0 + 24);
            Assert.InRange(video.RgbaFrame[center + 1], 0x20 - 24, 0x20 + 24);
            Assert.InRange(video.RgbaFrame[center + 2], 0x10 - 24, 0x10 + 24);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Movie_without_a_decoder_reports_the_avi_size_so_the_game_keeps_running()
    {
        // SCP: Containment Breach sizes CreateImage from BlitzMovie_GetWidth/GetHeight. Without
        // ffmpeg on Linux or Media Foundation on Windows N, the size must still come from the file.
        var factory = LegacyGraphics.MovieVideoFactory;
        var path = Path.Combine(Path.GetTempPath(), $"blitzcs-movie-{Guid.NewGuid():N}.avi");
        File.WriteAllBytes(path, Avi(16, 12, frames: 8));
        int movie = 0;
        try
        {
            LegacyGraphics.MovieVideoFactory = _ => throw new System.ComponentModel.Win32Exception(2, "ffprobe");
            Assert.Equal(1, LegacyGraphics.BlitzMovie_Open(path));
            Assert.Equal(16, LegacyGraphics.BlitzMovie_GetWidth());
            Assert.Equal(12, LegacyGraphics.BlitzMovie_GetHeight());
            LegacyGraphics.BlitzMovie_Close();

            LegacyGraphics.MovieVideoFactory = _ => throw new System.Runtime.InteropServices.COMException(
                "No decoder", unchecked((int)0xC00D5212));
            movie = LegacyGraphics.OpenMovie(path);
            Assert.NotEqual(0, movie);
            Assert.Equal(16, LegacyGraphics.MovieWidth(movie));
            Assert.Equal(12, LegacyGraphics.MovieHeight(movie));

            Assert.Equal(0, LegacyGraphics.BlitzMovie_Open(path + ".missing.avi"));
            // A movie that is not an AVI has no size to report: it fails to open, as in Blitz3D.
            LegacyGraphics.MovieVideoFactory = _ => throw new System.ComponentModel.Win32Exception(2, "ffprobe");
            Assert.Equal(0, LegacyGraphics.BlitzMovie_Open(path + ".missing.avi"));
            Assert.Equal(0, LegacyGraphics.OpenMovie(path + ".missing.avi"));
        }
        finally
        {
            LegacyGraphics.CloseMovie(movie);
            LegacyGraphics.BlitzMovie_Close();
            LegacyGraphics.MovieVideoFactory = factory;
            File.Delete(path);
        }
    }

    /// <summary>An uncompressed 24-bit AVI at 4 frames per second.</summary>
    private static byte[] Avi(int width, int height, int frames)
    {
        static byte[] Chunk(string tag, byte[] data)
        {
            var bytes = new List<byte>(System.Text.Encoding.ASCII.GetBytes(tag));
            bytes.AddRange(BitConverter.GetBytes(data.Length));
            bytes.AddRange(data);
            if (data.Length % 2 == 1) bytes.Add(0);
            return [.. bytes];
        }
        static byte[] List(string kind, params byte[][] chunks) =>
            Chunk("LIST", [.. System.Text.Encoding.ASCII.GetBytes(kind), .. chunks.SelectMany(c => c)]);
        static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

        int row = (width * 3 + 3) & ~3, size = row * height;
        var avih = Ints(250000, size * 4, 0, 0x10, frames, 0, 1, size, width, height, 0, 0, 0, 0);
        byte[] strh = [.. "vidsDIB "u8.ToArray(), .. Ints(0, 0, 0, 1, 4, 0, frames, size, -1, 0),
            .. BitConverter.GetBytes((short)0), .. BitConverter.GetBytes((short)0),
            .. BitConverter.GetBytes((short)width), .. BitConverter.GetBytes((short)height)];
        byte[] strf = [.. Ints(40, width, height), .. BitConverter.GetBytes((short)1), .. BitConverter.GetBytes((short)24),
            .. Ints(0, size, 0, 0, 0, 0)];
        var movi = List("movi", [.. Enumerable.Range(0, frames).Select(_ => Chunk("00db", new byte[size]))]);
        var header = List("hdrl", Chunk("avih", avih), List("strl", Chunk("strh", strh), Chunk("strf", strf)));
        return Chunk("RIFF", [.. "AVI "u8.ToArray(), .. header, .. movi]);
    }

    [Fact]
    public void IndependentMovieHandlesHaveSeparateClocksAndDisposeOnClose()
    {
        var factory = LegacyGraphics.MovieVideoFactory;
        var clock = LegacyGraphics.MovieClock100ns;
        long time = 0;
        var first = new TestVideo();
        var second = new TestVideo();
        int a = 0, b = 0;
        try
        {
            LegacyGraphics.MovieVideoFactory = path => path == "a" ? first : second;
            LegacyGraphics.MovieClock100ns = () => time;
            a = LegacyGraphics.OpenMovie("a");
            time = 50;
            b = LegacyGraphics.OpenMovie("b");
            Assert.NotEqual(a, b);
            Assert.Equal(2, LegacyGraphics.MovieWidth(a));
            Assert.Equal(1, LegacyGraphics.MovieHeight(b));
            time = 101;
            Assert.Equal(0, LegacyGraphics.MoviePlaying(a));
            Assert.Equal(1, LegacyGraphics.MoviePlaying(b));
            LegacyGraphics.CloseMovie(a);
            Assert.True(first.Disposed);
            Assert.False(second.Disposed);
        }
        finally
        {
            LegacyGraphics.CloseMovie(a);
            LegacyGraphics.CloseMovie(b);
            LegacyGraphics.MovieVideoFactory = factory;
            LegacyGraphics.MovieClock100ns = clock;
        }
    }

    internal static void RunSmoke()
    {
        var factory = LegacyGraphics.MovieVideoFactory;
        var clock = LegacyGraphics.MovieClock100ns;
        long time = 0;
        var video = new TestVideo();
        LegacyGraphics.ResetForTests();
        try
        {
            LegacyGraphics.MovieVideoFactory = _ => video;
            LegacyGraphics.MovieClock100ns = () => time;
            LegacyGraphics.Graphics3D(64, 48);
            var image = LegacyGraphics.CreateImage(2, 1);
            Assert.Equal(1, LegacyGraphics.BlitzMovie_OpenDecodeToImage("fixture.avi", image));
            LegacyGraphics.BlitzMovie_Play();
            LegacyGraphics.CopyRect(0, 0, 2, 1, 10, 10, LegacyGraphics.ImageBuffer(image), LegacyGraphics.BackBuffer());
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(10, 10).R);
            time = 20;
            LegacyGraphics.CopyRect(0, 0, 2, 1, 10, 10, LegacyGraphics.ImageBuffer(image), LegacyGraphics.BackBuffer());
            Assert.Equal((byte)255, LegacyGraphics.ReadPixelForTesting(10, 10).G);
            LegacyGraphics.FreeImage(image);
            Assert.True(video.Disposed);
            Assert.Equal(0, LegacyGraphics.BlitzMovie_Play());
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyGraphics.MovieVideoFactory = factory;
            LegacyGraphics.MovieClock100ns = clock;
        }
    }

    private sealed class TestVideo : IMovieVideo
    {
        public int Width => 2;
        public int Height => 1;
        public long Duration100ns => 100;
        public byte[] RgbaFrame { get; } = new byte[8];
        public long FrameTimestamp100ns { get; private set; } = -1;
        public bool Disposed { get; private set; }
        public bool DecodeAt(long time)
        {
            if (FrameTimestamp100ns == time) return false;
            FrameTimestamp100ns = time;
            for (var offset = 0; offset < 8; offset += 4)
            {
                RgbaFrame[offset] = time < 10 ? (byte)255 : (byte)0;
                RgbaFrame[offset + 1] = time < 10 ? (byte)0 : (byte)255;
                RgbaFrame[offset + 3] = 255;
            }
            return true;
        }
        public void SeekToStart() => FrameTimestamp100ns = -1;
        public void Dispose() => Disposed = true;
    }
}
