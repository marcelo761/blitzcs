using System.Numerics;

namespace Blitz3DCS.Engine;

public delegate void VertexWriter(int surface, int index, float x, float y, float z);
public delegate int VertexAdder(int surface, float x, float y, float z, float u, float v, float w);

/// <summary>Periodic, byte-quantized height field. Queries always use full-resolution samples.</summary>
public sealed class TerrainGrid
{
    private readonly byte[] heights;
    private int divisions;
    private bool shading, morph;
    public int Size { get; }

    public TerrainGrid(int size, ReadOnlySpan<byte> rgba = default)
    {
        if (size is < 1 or > 8192 || !BitOperations.IsPow2(size))
            throw new ArgumentOutOfRangeException(nameof(size), "Terrain size must be a power of two from 1 to 8192.");
        Size = size;
        heights = new byte[size * size];
        SetDetail(2000, false);
        if (rgba.IsEmpty) return;
        if (rgba.Length != size * size * 4) throw new ArgumentException("Expected a square RGBA height map.");
        for (int y = 0, i = 0; y < size; y++)
            for (int x = 0; x < size; x++, i += 4)
                heights[(size - 1 - y) * size + x] = Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2]));
    }

    public TerrainGrid Copy()
    {
        var copy = new TerrainGrid(Size) { divisions = divisions, shading = shading, morph = morph };
        heights.CopyTo(copy.heights, 0);
        return copy;
    }

    private int Index(int x, int z) => (z & (Size - 1)) * Size + (x & (Size - 1));
    private float Sample(int x, int z) => heights[Index(x, z)] / 255f;
    public float Height(int x, int z) => (uint)x <= Size && (uint)z <= Size ? Sample(x, z) : 0;

    private float Interpolate(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float a = float.Lerp(Height(ix, iz), Height(ix + 1, iz), x - ix);
        float b = float.Lerp(Height(ix, iz + 1), Height(ix + 1, iz + 1), x - ix);
        return float.Lerp(a, b, z - iz);
    }

    public SceneVector3 Project(SceneTransform world, float x, float y, float z)
    {
        var p = world.InverseTransformPoint(new SceneVector3(x, y, z));
        return world.TransformPoint(new SceneVector3(p.X, Interpolate(p.X, p.Z), p.Z));
    }

    // Uniform triangle budget. Fractional samples blend adjacent heights in morph mode.
    public void SetDetail(int triangles, bool blend)
    {
        divisions = Math.Clamp((int)Math.Sqrt(Math.Max(2, triangles) / 2d), 1, Math.Min(Size, 1024));
        morph = blend;
    }

    public void SetShading(bool enabled) => shading = enabled;

    public void Build(int surface, VertexAdder add, Func<int, int, int, int, int> triangle, VertexWriter normal)
    {
        for (int j = 0; j <= divisions; j++)
        {
            for (int i = 0; i <= divisions; i++)
            {
                var p = Point(i, j);
                int v = add(surface, p.X, p.Y, p.Z, p.X, Size - p.Z, 1);
                WriteNormal(surface, v, p, normal);
                if (i == 0 || j == 0) continue;
                int a = v - divisions - 2;
                triangle(surface, a, v - 1, v);
                triangle(surface, a, v, a + 1);
            }
        }
    }

    private Vector3 Point(int i, int j)
    {
        float x = i * Size / (float)divisions, z = j * Size / (float)divisions;
        if (!morph) { x = MathF.Round(x); z = MathF.Round(z); }
        return new Vector3(x, Interpolate(x, z), z);
    }

    private void WriteNormal(int surface, int v, Vector3 point, VertexWriter normal)
    {
        var n = Vector3.UnitY;
        if (shading)
        {
            int x = (int)MathF.Round(point.X), z = (int)MathF.Round(point.Z);
            n = Vector3.Normalize(new Vector3(Sample(x - 1, z) - Sample(x + 1, z), 2,
                Sample(x, z - 1) - Sample(x, z + 1)));
        }
        normal(surface, v, n.X, n.Y, n.Z);
    }

    public void Modify(int surface, int x, int z, float height, VertexWriter position, VertexWriter normal)
    {
        if ((uint)x > Size || (uint)z > Size) return;
        heights[Index(x, z)] = (byte)(Math.Clamp(height, 0, 1) * 255f);
        // Update the local patch and its wrapped copies at the tile boundary.
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int u = (x + dx * Size) * divisions / Size;
            int v = (z + dz * Size) * divisions / Size;
            for (int j = Math.Max(0, v - 2); j <= Math.Min(divisions, v + 2); j++)
            for (int i = Math.Max(0, u - 2); i <= Math.Min(divisions, u + 2); i++)
            {
                int index = j * (divisions + 1) + i;
                var p = Point(i, j);
                position(surface, index, p.X, p.Y, p.Z);
                WriteNormal(surface, index, p, normal);
            }
        }
    }
}
