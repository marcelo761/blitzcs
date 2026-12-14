using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>Inverse-map pixel centers through a Blitz 2x2 image transform about its drawing handle.</summary>
public sealed class ImageTransform
{
    private readonly int width, height;
    private readonly Vector2 origin;
    private readonly Matrix3x2 inverse;
    public int Width { get; }
    public int Height { get; }
    public int HandleX { get; }
    public int HandleY { get; }

    public ImageTransform(int width, int height, int handleX, int handleY, float a, float b, float c, float d)
    {
        this.width = width;
        this.height = height;
        origin = new(handleX, handleY);
        var matrix = new Matrix3x2(a, b, c, d, 0, 0);
        if (!Matrix3x2.Invert(matrix, out inverse)) throw new ArgumentException("Singular image transform.");
        Vector2 Corner(float x, float y) => Vector2.Transform(new Vector2(x, y) - origin, matrix);
        var p = Corner(0, 0);
        var q = Corner(width, 0);
        var r = Corner(width, height);
        var s = Corner(0, height);
        var min = Vector2.Min(Vector2.Min(p, q), Vector2.Min(r, s));
        var max = Vector2.Max(Vector2.Max(p, q), Vector2.Max(r, s));
        checked
        {
            HandleX = -(int)MathF.Floor(min.X);
            HandleY = -(int)MathF.Floor(min.Y);
            Width = (int)MathF.Ceiling(max.X) + HandleX;
            Height = (int)MathF.Ceiling(max.Y) + HandleY;
            if (Width <= 0 || Height <= 0 || Width > 16384 || Height > 16384)
                throw new ArgumentOutOfRangeException(nameof(width), "Unsupported transformed image dimensions.");
        }
    }

    public byte[] Apply(byte[] rgba, bool filter, byte red, byte green, byte blue, byte alpha)
    {
        if (rgba.Length != checked(width * height * 4)) throw new ArgumentException("Invalid frame size.");
        var pixels = new byte[checked(Width * Height * 4)];
        var background = new Vector4(red, green, blue, alpha);
        Vector4 At(int x, int y)
        {
            if ((uint)x >= width || (uint)y >= height) return background;
            int i = (y * width + x) * 4;
            return new Vector4(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]);
        }

        for (int y = 0, dest = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            var source = Vector2.Transform(new Vector2(x + .5f - HandleX, y + .5f - HandleY), inverse) + origin;
            if (filter) source -= new Vector2(.5f);
            int sx = (int)MathF.Floor(source.X), sy = (int)MathF.Floor(source.Y);
            var color = At(sx, sy);
            if (filter)
            {
                float tx = source.X - sx, ty = source.Y - sy;
                color = Vector4.Lerp(Vector4.Lerp(color, At(sx + 1, sy), tx),
                    Vector4.Lerp(At(sx, sy + 1), At(sx + 1, sy + 1), tx), ty);
            }
            pixels[dest++] = (byte)MathF.Round(color.X);
            pixels[dest++] = (byte)MathF.Round(color.Y);
            pixels[dest++] = (byte)MathF.Round(color.Z);
            pixels[dest++] = (byte)MathF.Round(color.W);
        }
        return pixels;
    }
}
