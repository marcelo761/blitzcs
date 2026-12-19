using System.Numerics;

namespace Blitz3DCS.Engine;

public delegate void VertexWriter(int surface, int index, float x, float y, float z);
public delegate int VertexAdder(int surface, float x, float y, float z, float u, float v, float w);

/// <summary>
/// Port of Blitz3D's MD2Rep and MD2Model: Quake II mesh frames with the original vertex normal table, and a
/// playback cursor that follows MD2Model::startMD2Anim and MD2Model::animate.
/// </summary>
public sealed class Md2Animation
{
    private const int Transitioning = 0x8000;
    private readonly Vector3[][] frames;
    private readonly byte[][] normals;
    private readonly (int Vertex, Vector2 UV)[] vertices;
    private readonly int[] triangles;
    private Vector3[]? transitionPositions, transitionNormals;
    private int animMode, animFirst, animLast, animLength, renderA, renderB;
    private float animTime, animSpeed, renderT, transitionTime, transitionSpeed;

    public float Time => animTime;
    public int Length => frames.Length;
    public bool Playing => animMode != 0;

    /// <summary>MD2Model's copy constructor: shares the frames, and the copy starts stopped at frame zero.</summary>
    public Md2Animation Copy()
    {
        var copy = (Md2Animation)MemberwiseClone();
        copy.animMode = copy.renderA = copy.renderB = 0;
        copy.animTime = copy.renderT = 0;
        copy.transitionPositions = copy.transitionNormals = null;
        return copy;
    }

    public Md2Animation(Stream input)
    {
        using var reader = new BinaryReader(input, System.Text.Encoding.ASCII, leaveOpen: true);
        if (reader.ReadUInt32() != 0x32504449 || reader.ReadInt32() != 8)
            throw new InvalidDataException("Expected an IDP2 version 8 model.");
        int width = reader.ReadInt32(), height = reader.ReadInt32(), stride = reader.ReadInt32();
        reader.ReadInt32(); // skins: MD2Rep never reads them
        int count = reader.ReadInt32(), uvCount = reader.ReadInt32(), faces = reader.ReadInt32();
        reader.ReadInt32(); // GL commands
        int frameCount = reader.ReadInt32();
        reader.ReadInt32(); // skin offset
        int uvOffset = reader.ReadInt32(), faceOffset = reader.ReadInt32(), frameOffset = reader.ReadInt32();
        reader.ReadInt32(); // GL command offset
        int end = reader.ReadInt32();
        if (count is < 1 or > 65536 || uvCount is < 1 or > 65536 ||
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
                // setTriangle( k,verts[0],verts[2],verts[1] )
                triangles[3 * f + (i == 0 ? 0 : 3 - i)] = index;
            }
        }
        vertices = points.ToArray();
        frames = new Vector3[frameCount][];
        normals = new byte[frameCount][];
        for (int f = 0; f < frames.Length; f++)
        {
            input.Position = frameOffset + (long)f * stride;
            // Scale, translation and bytes are swizzled to (y, z, x).
            var scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var offset = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            input.Position += 16; // frame name
            var positions = frames[f] = new Vector3[count];
            var normalIndices = normals[f] = new byte[count];
            for (int i = 0; i < count; i++)
            {
                byte x = reader.ReadByte(), y = reader.ReadByte(), z = reader.ReadByte();
                normalIndices[i] = reader.ReadByte();
                positions[i] = new Vector3(y * scale.Y + offset.Y, z * scale.Z + offset.Z, x * scale.X + offset.X);
            }
        }
    }

    private static Vector3 TableNormal(byte index) => index < Md2Normals.Table.Length ? Md2Normals.Table[index] : Vector3.Zero;

    // Frame indices past the clip read beyond MD2Rep's frame vector; the nearest frame stands in for that memory.
    private int Frame(int index) => Math.Clamp(index, 0, frames.Length - 1);

    public void Build(int surface, VertexAdder add, Func<int, int, int, int, int> triangle, VertexWriter normal)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            var (index, uv) = vertices[i];
            var p = frames[0][index];
            int v = add(surface, p.X, p.Y, p.Z, uv.X, uv.Y, 1);
            var n = TableNormal(normals[0][index]);
            normal(surface, v, n.X, n.Y, n.Z);
        }
        for (int i = 0; i < triangles.Length; i += 3)
            triangle(surface, triangles[i], triangles[i + 1], triangles[i + 2]);
    }

    /// <summary>MD2Model::startMD2Anim, with AnimateMD2's argument order.</summary>
    public void Start(int mode, float speed, int first, int last, float transition)
    {
        if (last < first) (first, last) = (last, first);
        first = first < 0 ? 0 : first >= Length ? Length - 1 : first;
        last = last < 0 ? 0 : last >= Length ? Length - 1 : last;
        if (transition > 0)
        {
            if (transitionPositions is null)
            {
                transitionPositions = new Vector3[vertices.Length];
                transitionNormals = new Vector3[vertices.Length];
            }
            if ((animMode & Transitioning) != 0) BlendTransition((int)animTime, transitionTime);
            else
                for (int i = 0; i < vertices.Length; i++)
                    (transitionPositions[i], transitionNormals![i]) = Interpolate(i, renderA, renderB, renderT);
            transitionSpeed = 1 / transition;
            transitionTime = 0;
            mode |= Transitioning;
        }
        animFirst = first;
        animLast = last;
        animLength = last - first;
        animSpeed = speed;
        animTime = (mode & 0x7fff) == 1 || animSpeed >= 0 ? animFirst : animLast;
        animMode = mode;
        if (animSpeed == 0 || animLength == 0)
        {
            renderA = renderB = (int)animTime;
            renderT = 0;
            animMode &= Transitioning;
        }
    }

    /// <summary>MD2Model::animate. A transition advances one step per update, whatever the elapsed time.</summary>
    public void Advance(float elapsed)
    {
        if (animMode == 0) return;
        if ((animMode & Transitioning) != 0)
        {
            transitionTime += transitionSpeed;
            if (transitionTime < 1) return;
            animMode &= ~Transitioning;
            if (animMode == 0) return;
        }
        animTime = animTime + animSpeed * elapsed;
        if (animTime < animFirst)
        {
            switch (animMode)
            {
                case 1: animTime += animLength; break;
                case 2: animTime = animFirst + (animFirst - animTime); animSpeed = -animSpeed; break;
                default: animTime = animFirst; animMode = 0; break;
            }
        }
        else if (animTime >= animLast)
        {
            switch (animMode)
            {
                case 1: animTime -= animLength; break;
                case 2: animTime = animLast - (animTime - animLast); animSpeed = -animSpeed; break;
                default: animTime = animLast; animMode = 0; break;
            }
        }
        renderA = (int)MathF.Floor(animTime);
        renderB = renderA + 1;
        if (animMode == 1 && renderB == animLast) renderB = animFirst;
        renderT = animTime - renderA;
    }

    private (Vector3, Vector3) Interpolate(int vertex, int a, int b, float t)
    {
        int index = vertices[vertex].Vertex, fa = Frame(a), fb = Frame(b);
        Vector3 pa = frames[fa][index], pb = frames[fb][index];
        Vector3 na = TableNormal(normals[fa][index]), nb = TableNormal(normals[fb][index]);
        return ((pb - pa) * t + pa, (nb - na) * t + na);
    }

    private void BlendTransition(int frame, float t)
    {
        int f = Frame(frame);
        for (int i = 0; i < vertices.Length; i++)
        {
            int index = vertices[i].Vertex;
            transitionPositions![i] += (frames[f][index] - transitionPositions[i]) * t;
            transitionNormals![i] += (TableNormal(normals[f][index]) - transitionNormals[i]) * t;
        }
    }

    /// <summary>MD2Rep::render: the current frames, or the transition snapshot easing toward the start frame.</summary>
    public void Write(int surface, VertexWriter position, VertexWriter normal)
    {
        bool transitioning = (animMode & Transitioning) != 0;
        int target = Frame((int)animTime);
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p, n;
            if (transitioning)
            {
                int index = vertices[i].Vertex;
                Vector3 pa = transitionPositions![i], na = transitionNormals![i];
                p = (frames[target][index] - pa) * transitionTime + pa;
                n = (TableNormal(normals[target][index]) - na) * transitionTime + na;
            }
            else (p, n) = Interpolate(i, renderA, renderB, renderT);
            position(surface, i, p.X, p.Y, p.Z);
            normal(surface, i, n.X, n.Y, n.Z);
        }
    }
}
