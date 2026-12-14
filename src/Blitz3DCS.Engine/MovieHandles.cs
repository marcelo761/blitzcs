using System.Runtime.InteropServices;

namespace Blitz3DCS.Engine;

/// <summary>Opaque movie handles independent of the BlitzMovie decoder extension.</summary>
public interface IMovieFrames : IDisposable
{
    int Width { get; }
    int Height { get; }
    bool Playing { get; }
    byte[] RgbaFrame { get; }
    void Play();
    bool Update();
}

/// <summary>Owns one lazily allocated image per movie. Polling can advance playback before drawing.</summary>
public sealed class MovieHandles(Func<int, int, int> createImage, Action<int> freeImage,
    Action<int, byte[]> upload, Action<int, int, int> draw)
{
    private sealed class Movie(IMovieFrames frames)
    {
        internal readonly IMovieFrames Frames = frames;
        internal int Image, Width, Height;
        internal byte[]? Scaled;
        internal bool Dirty = true;

        internal bool Advance()
        {
            if (Frames.Playing) Dirty |= Frames.Update();
            return Frames.Playing;
        }
    }

    private int next;
    private readonly Dictionary<int, Movie> movies = [];

    public int Open(IMovieFrames frames)
    {
        try
        {
            frames.Play();
            int handle = checked(++next);
            movies.Add(handle, new Movie(frames));
            return handle;
        }
        catch { frames.Dispose(); throw; }
    }

    public int Width(int id) => movies.GetValueOrDefault(id)?.Frames.Width ?? 0;
    public int Height(int id) => movies.GetValueOrDefault(id)?.Frames.Height ?? 0;
    public int Playing(int id) => movies.TryGetValue(id, out var movie) && movie.Advance() ? 1 : 0;

    public int Draw(int id, int x, int y, int width, int height)
    {
        if (!movies.TryGetValue(id, out var movie) || !movie.Advance()) return 0;
        var frames = movie.Frames;
        if (width < 0) width = frames.Width;
        if (height < 0) height = frames.Height;
        if (width == 0 || height == 0) return 1;
        if (width != movie.Width || height != movie.Height)
        {
            int image = createImage(width, height);
            if (image == 0) return 0;
            if (movie.Image != 0) freeImage(movie.Image);
            movie.Image = image;
            movie.Width = width;
            movie.Height = height;
            movie.Scaled = null;
            movie.Dirty = true;
        }
        if (movie.Dirty)
        {
            var pixels = frames.RgbaFrame;
            if (width != frames.Width || height != frames.Height)
            {
                movie.Scaled ??= new byte[checked(width * height * 4)];
                var source = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
                var target = MemoryMarshal.Cast<byte, uint>(movie.Scaled.AsSpan());
                for (int row = 0; row < height; row++)
                {
                    int start = (int)((long)row * frames.Height / height) * frames.Width;
                    for (int col = 0; col < width; col++)
                        target[row * width + col] = source[start + (int)((long)col * frames.Width / width)];
                }
                pixels = movie.Scaled;
            }
            upload(movie.Image, pixels);
            movie.Dirty = false;
        }
        draw(movie.Image, x, y);
        return 1;
    }

    public void Close(int id)
    {
        if (!movies.Remove(id, out var movie)) return;
        try { movie.Frames.Dispose(); }
        finally { if (movie.Image != 0) freeImage(movie.Image); }
    }

    public void Clear()
    {
        foreach (var id in movies.Keys.ToArray()) Close(id);
    }
}
