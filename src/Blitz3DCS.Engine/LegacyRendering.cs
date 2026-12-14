using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>File-name filters apply to loaded textures, never to blank render targets.</summary>
public sealed class TextureFilters
{
    private readonly List<(string Match, int Flags)> filters = [("", 1 | 8)];

    public void Reset()
    {
        Clear();
        Add("", 1 | 8);
    }
    public void Clear() => filters.Clear();
    public void Add(string match, int flags) => filters.Add((match, flags));
    public int Apply(string file, int flags)
    {
        foreach (var rule in filters)
            if (file.Contains(rule.Match, StringComparison.OrdinalIgnoreCase)) flags |= rule.Flags;
        return flags;
    }
}

/// <summary>Blitz3D LightMesh bakes additive lighting into local vertex colors.</summary>
public readonly struct MeshLight(float red, float green, float blue, float range, float x, float y, float z)
{
    private readonly Vector3 rgb = new Vector3(red, green, blue) / 255f;
    private readonly Vector3 origin = new(x, y, z);

    public Vector4 Apply(Vector3 position, Vector3 normal, Vector4 color)
    {
        float factor = 1;
        if (range != 0)
        {
            var offset = origin - position;
            float dot = Vector3.Dot(normal, offset);
            if (dot <= 0) return color;
            factor = range * dot / (normal.Length() * offset.LengthSquared());
        }
        return Vector4.Clamp(color + new Vector4(rgb * factor, 0), Vector4.Zero, Vector4.One);
    }
}
