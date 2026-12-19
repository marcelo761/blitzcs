using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static MoviePlayback? _movie;
#if BLITZ_VULKAN
    internal static Func<string, IMovieVideo> MovieVideoFactory = path =>
        OperatingSystem.IsWindows() ? new MediaFoundationVideo(path) : new LinuxVideo(path);
#else
    internal static Func<string, IMovieVideo> MovieVideoFactory = path => new MediaFoundationVideo(path);
#endif
    internal static Func<long> MovieClock100ns = () => Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()).Ticks;

    private static readonly Blitz3DCS.Engine.MovieHandles Movies = new(
        (w, h) =>
        {
            int image = CreateImage(w, h);
            if (image != 0) HandleImage(image, 0, 0);
            return image;
        }, FreeImage,
        (image, pixels) =>
        {
            var target = GetImage(image);
            var texture = GetTexture(target.Texture);
            RequireRenderer().UpdateTexturePixels(texture.Frames[0].Resource, 0, 0, target.Width, target.Height, pixels);
        }, (image, x, y) => DrawBlock(image, x, y));

    public static int OpenMovie(string file)
    {
        CheckThreadIfStarted();
        if (string.IsNullOrWhiteSpace(file)) return 0;
        try { var playback = new MoviePlayback(OpenVideo(file), MovieClock100ns); lock (Movies) return Movies.Open(playback); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or COMException
            or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        { return 0; }
    }

    private static bool _warnedMissingDecoder;

    private static IMovieVideo OpenVideo(string file)
    {
        var path = file.Replace('\\', Path.DirectorySeparatorChar);
        try { return MovieVideoFactory(path); }
        // Win32Exception: ffprobe or ffmpeg is not installed. COMException: Media Foundation is
        // missing or has no decoder for the file. Keep the movie's size so the game goes on.
        catch (Exception ex) when ((ex is System.ComponentModel.Win32Exception or COMException or PlatformNotSupportedException
            || ex is InvalidDataException && File.Exists(path)) && AviHeaderVideo.TryOpen(path) is { } blank)
        {
            if (!_warnedMissingDecoder)
            {
                _warnedMissingDecoder = true;
                Console.Error.WriteLine($"BlitzCS could not decode {Path.GetFileName(path)} ({ex.Message}). "
                    + "Movies play without a picture. Install ffmpeg on Linux or the Media Feature Pack on Windows N.");
            }
            return blank;
        }
    }

    // A FastPointer thread may draw a movie while the main loop polls MoviePlaying or closes it.
    public static int MovieWidth(int movie) { lock (Movies) return Movies.Width(movie); }
    public static int MovieHeight(int movie) { lock (Movies) return Movies.Height(movie); }
    public static int MoviePlaying(int movie) { lock (Movies) return Movies.Playing(movie); }
    public static int DrawMovie(int movie, int x = 0, int y = 0, int width = -1, int height = -1)
    {
        lock (Movies) return Movies.Draw(movie, x, y, width, height);
    }
    public static void CloseMovie(int movie) { lock (Movies) Movies.Close(movie); }

    public static int BlitzMovie_Open(string file)
    {
        CheckThreadIfStarted();
        BlitzMovie_Close();
        try
        {
            _movie = new MoviePlayback(OpenVideo(file), MovieClock100ns);
            return 1;
        }
        catch (IOException) { return 0; }
        catch (InvalidDataException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (COMException) { return 0; }
        catch (System.ComponentModel.Win32Exception) { return 0; }
        catch (PlatformNotSupportedException) { return 0; }
    }

    public static void BlitzMovie_Close()
    {
        CheckThreadIfStarted();
        _movie?.Dispose();
        _movie = null;
    }

    public static int BlitzMovie_GetWidth() => _movie?.Video.Width ?? 0;
    public static int BlitzMovie_GetHeight() => _movie?.Video.Height ?? 0;

    public static int BlitzMovie_OpenDecodeToImage(string file, int image, int looping = 0)
    {
        var target = GetImage(image);
        if (BlitzMovie_Open(file) == 0) return 0;
        if (target.Width != _movie!.Video.Width || target.Height != _movie.Video.Height)
        {
            BlitzMovie_Close();
            throw new ArgumentException("The movie image must match the video dimensions.", nameof(image));
        }
        _movie.Image = image;
        _movie.Looping = looping != 0;
        UpdateMovieImage(image);
        return 1;
    }

    public static int BlitzMovie_Play()
    {
        CheckThreadIfStarted();
        if (_movie is null) return 0;
        _movie.Play();
        return 1;
    }

    public static int BlitzMovie_Stop()
    {
        CheckThreadIfStarted();
        if (_movie is null) return 0;
        _movie.Stop();
        return 1;
    }

    private static void UpdateMovieImage(int image)
    {
        if (_movie is null || _movie.Image != image || !_movie.Update()) return;
        CheckThreadIfStarted();
        var target = GetImage(image);
        EnsureTextureUnlocked(GetTexture(target.Texture));
        var video = _movie.Video;
        if (target.Width != video.Width || target.Height != video.Height)
            throw new InvalidOperationException("The movie target image dimensions changed during playback.");
        var texture = GetTexture(target.Texture);
        RequireRenderer().UpdateTexturePixels(texture.Frames[0].Resource, 0, 0,
            video.Width, video.Height, video.RgbaFrame);
    }
}
