using System.Numerics;

namespace Blitz3DCS.Engine;

/// <summary>Quake II mesh data with an independent playback cursor for each entity.</summary>
public sealed class Md2Animation
{
    private readonly Vector3[][] frames;
    private readonly (int Vertex, Vector2 UV)[] vertices;
    private readonly int[] triangles;
    private Vector3[]? transition;
    private float blend, duration, speed;
    private int first, last, mode;
    public float Time { get; private set; }
    public int Length => frames.Length;
    public bool Playing => mode != 0 || transition != null;

    public Md2Animation Copy()
    {
        // Frame data and transition snapshots are immutable.
        return (Md2Animation)MemberwiseClone();
    }

    public Md2Animation(Stream input)
    {
        using var reader = new BinaryReader(input, System.Text.Encoding.ASCII, leaveOpen: true);
        if (reader.ReadUInt32() != 0x32504449 || reader.ReadInt32() != 8)
            throw new InvalidDataException("Expected an IDP2 version 8 model.");
        int width = reader.ReadInt32(), height = reader.ReadInt32(), stride = reader.ReadInt32();
        reader.ReadInt32(); // skin count
        int count = reader.ReadInt32(), uvCount = reader.ReadInt32(), faces = reader.ReadInt32();
        reader.ReadInt32(); // command count
        int frameCount = reader.ReadInt32();
        reader.ReadInt32(); // skins
        int uvOffset = reader.ReadInt32(), faceOffset = reader.ReadInt32(), frameOffset = reader.ReadInt32();
        reader.ReadInt32(); // commands
        int end = reader.ReadInt32();
        if (width <= 0 || height <= 0 || count is < 1 or > 65536 || uvCount is < 1 or > 65536 ||
            faces is < 1 or > 1_000_000 || frameCount is < 1 or > 65536 || (long)count * frameCount > 16_777_216 ||
            stride < 40 + count * 4 || uvOffset < 68 || faceOffset < 68 || frameOffset < 68 ||
            uvOffset + 4L * uvCount > end || faceOffset + 12L * faces > end ||
            frameOffset + (long)stride * frameCount > end || end > input.Length)
            throw new InvalidDataException("Invalid MD2 section sizes.");

        input.Position = uvOffset;
        var uv = new Vector2[uvCount];
        for (int i = 0; i < uv.Length; i++)
            uv[i] = new Vector2(reader.ReadInt16() / (float)width, reader.ReadInt16() / (float)height);
        input.Position = faceOffset;
        var map = new Dictionary<(int, int), int>();
        var points = new List<(int, Vector2)>();
        triangles = new int[faces * 3];
        Span<int> indices = stackalloc int[3];
        for (int f = 0; f < faces; f++)
        {
            for (int i = 0; i < 3; i++) indices[i] = reader.ReadUInt16();
            for (int i = 0; i < 3; i++)
            {
                int v = indices[i], t = reader.ReadUInt16();
                if (v >= count || t >= uv.Length) throw new InvalidDataException("Invalid MD2 face index.");
                if (!map.TryGetValue((v, t), out int index))
                {
                    map.Add((v, t), index = points.Count);
                    points.Add((v, uv[t]));
                }
                triangles[3 * f + (i == 0 ? 0 : 3 - i)] = index;
            }
        }
        vertices = points.ToArray();
        frames = new Vector3[frameCount][];
        for (int f = 0; f < frames.Length; f++)
        {
            input.Position = frameOffset + (long)f * stride;
            var scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var offset = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            input.Position += 16; // frame label
            var positions = frames[f] = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var raw = new Vector3(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                reader.ReadByte(); // hosts recalculate smooth normals from the interpolated geometry
                var p = raw * scale + offset;
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) throw new InvalidDataException("Invalid MD2 position.");
                positions[i] = new Vector3(p.Y, p.Z, p.X);
            }
        }
    }

    public void Build(int surface, VertexAdder add, Func<int, int, int, int, int> triangle)
    {
        foreach (var (index, uv) in vertices)
        {
            var p = frames[0][index];
            add(surface, p.X, p.Y, p.Z, uv.X, uv.Y, 1);
        }
        for (int i = 0; i < triangles.Length; i += 3)
            triangle(surface, triangles[i], triangles[i + 1], triangles[i + 2]);
    }

    public void Start(int playback, float rate, int from, int to, float fade)
    {
        if (playback is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(playback));
        if (!float.IsFinite(rate) || !float.IsFinite(fade)) throw new ArgumentException("Invalid MD2 timing.");
        transition = fade > 0 ? Enumerable.Range(0, frames[0].Length).Select(Position).ToArray() : null;
        duration = fade;
        blend = 0;
        first = Math.Clamp(Math.Min(from, to), 0, Length - 1);
        last = Math.Clamp(Math.Max(from, to), 0, Length - 1);
        Time = playback == 1 || rate >= 0 ? first : last;
        speed = rate;
        mode = first == last || speed == 0 ? 0 : playback;
    }

    public void Advance(float elapsed)
    {
        if (!float.IsFinite(elapsed)) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (transition != null)
        {
            blend += elapsed / duration;
            if (blend < 1) return;
            transition = null;
        }
        if (mode == 0) return;
        double span = last - first;
        double next = Time - first + (double)speed * elapsed;
        if (mode == 1) next = (next % span + span) % span;
        else if (mode == 2)
        {
            next = (next % (2 * span) + 2 * span) % (2 * span);
            if (next >= span) { next = 2 * span - next; speed = -speed; }
        }
        else if (next < 0 || next >= span)
        {
            next = Math.Clamp(next, 0, span);
            mode = 0;
        }
        Time = (float)(first + next);
    }

    private Vector3 Position(int index)
    {
        int a = (int)Time, b = Math.Min(a + 1, last);
        if (mode == 1 && b == last) b = first;
        var p = Vector3.Lerp(frames[a][index], frames[b][index], Time - a);
        return transition == null ? p : Vector3.Lerp(transition[index], p, blend);
    }

    public void Write(int surface, VertexWriter write)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = Position(vertices[i].Vertex);
            write(surface, i, p.X, p.Y, p.Z);
        }
    }
}
