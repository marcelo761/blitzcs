using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Blitz3DCS.Engine;

/// <summary>
/// Reads a 3D Studio file as Blitz3D's Loader_3DS does (loader_3ds.cpp): each TRIMESH becomes a child mesh whose
/// world transform is its TRMATRIX, and the keyframer re-parents the meshes, adds $$$DUMMY nodes, moves geometry by
/// each node's pivot and, for animated loads, reads the position, rotation and scale tracks. The loader conversion
/// is applied while reading, as in the original.
/// </summary>
public static class ThreeDsModelLoader
{
    private const ushort Main = 0x4d4d, Scene = 0x3d3d, Object = 0x4000, TriangleMesh = 0x4100;
    private const ushort Vertices = 0x4110, Faces = 0x4120, FaceMaterial = 0x4130, Mapping = 0x4140, MeshMatrix = 0x4160;
    private const ushort Material = 0xafff, MaterialName = 0xa000, Diffuse = 0xa020, TextureMap = 0xa200, MapFile = 0xa300;
    private const ushort Keyframer = 0xb000, KeyframerHeader = 0xb00a, NodeInfo = 0xb002, NodeId = 0xb030, NodeHeader = 0xb010;
    private const ushort InstanceName = 0xb011, Pivot = 0xb013, PositionTrack = 0xb020, RotationTrack = 0xb021, ScaleTrack = 0xb022;
    private const ushort NoNode = 65535;
    private const float Epsilon = .000001f;

    /// <summary>Loads with the default 3DS conversion, which swaps Y and Z like Blitz3D.</summary>
    public static B3dModel Load(Stream stream) => Load(stream, LoaderConversion.SwapYZ);

    /// <summary>Loads and applies a LoaderMatrix conversion to the file's own coordinates.</summary>
    /// <param name="animate">False reads like LoadMesh (HINT_COLLAPSE: no tracks, no animator); true like LoadAnimMesh.</param>
    public static B3dModel Load(Stream stream, LoaderConversion conversion, bool animate = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var input = new Reader(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
        if (!input.TryReadChunk(out var id, out var main) || id != Main)
            throw new InvalidDataException("Missing 3DS main chunk.");
        var state = new LoadState(conversion, animate);
        while (main.TryReadChunk(out id, out var body))
        {
            if (id == Scene) ReadScene(body, state);
            else if (id == Keyframer) ReadKeyframer(body, state);
        }
        return new B3dModel(0, state.Root, state.Textures, state.Brushes, state.Animation, null);
    }

    private sealed class LoadState(LoaderConversion conversion, bool animate)
    {
        public readonly B3dNode Root = CreateNode("");
        public readonly List<B3dTexture> Textures = [];
        public readonly List<B3dBrush> Brushes = [];
        public readonly Dictionary<string, int> Materials = new(StringComparer.Ordinal);
        public readonly Dictionary<string, B3dNode> Names = new(StringComparer.Ordinal);
        public readonly Dictionary<int, B3dNode> Ids = [];
        public readonly Dictionary<B3dNode, B3dNode> Parents = [];
        public readonly Xform Conversion = new(V(conversion.I), V(conversion.J), V(conversion.K), Vector3.Zero);
        public readonly bool Converts = !conversion.IsIdentity;
        public readonly bool Flip = conversion.FlipsWinding;
        public readonly bool Animate = animate;
        public int Length;
        public B3dAnimation? Animation;

        public Xform World(B3dNode node) =>
            Parents.TryGetValue(node, out var parent) ? World(parent).Multiply(Xform.FromNode(node)) : Xform.FromNode(node);
    }

    private static void ReadScene(Reader scene, LoadState state)
    {
        // Materials and objects are read in file order: a face material named before its definition
        // gets the default brush, as materials_map[name] does in parseFaceMat.
        while (scene.TryReadChunk(out var id, out var child))
        {
            if (id == Object)
            {
                var name = child.ReadString();
                while (child.TryReadChunk(out var meshId, out var mesh))
                {
                    if (meshId != TriangleMesh) continue;
                    var node = CreateNode(name);
                    state.Root.Children.Add(node);
                    state.Parents[node] = state.Root;
                    state.Names[name] = node;
                    ReadMesh(mesh, node, state);
                }
            }
            else if (id == Material)
            {
                var brush = ReadMaterial(child, state.Textures);
                if (brush.Name.Length == 0) continue;
                state.Materials[brush.Name] = state.Brushes.Count;
                state.Brushes.Add(brush);
            }
        }
    }

    private static void ReadKeyframer(Reader keyframer, LoadState state)
    {
        while (keyframer.TryReadChunk(out var id, out var body))
        {
            if (id == KeyframerHeader)
            {
                body.ReadUInt16(); // Revision.
                body.ReadString(); // Source file name.
                state.Length = body.ReadUInt16();
            }
            else if (id == NodeInfo) ReadNode(body, state);
        }
        if (state.Animate)
        {
            state.Animation = new B3dAnimation(0, state.Length, 0);
            state.Root.Animation = state.Animation;
        }
    }

    // parseMeshInfo.
    private static void ReadNode(Reader input, LoadState state)
    {
        var name = "";
        var instance = "";
        var pivot = Vector3.Zero;
        var keys = new List<B3dAnimationKey>();
        int id = NoNode, parentId = NoNode;
        while (input.TryReadChunk(out var chunk, out var body))
        {
            switch (chunk)
            {
                case NodeId: id = body.ReadUInt16(); break;
                case NodeHeader:
                    name = body.ReadString();
                    body.ReadUInt16();
                    body.ReadUInt16();
                    parentId = body.ReadUInt16();
                    break;
                case InstanceName: instance = body.ReadString(); break;
                case Pivot:
                    pivot = new Vector3(body.ReadSingle(), body.ReadSingle(), body.ReadSingle());
                    if (state.Converts) pivot = state.Conversion.Apply(pivot);
                    break;
                case PositionTrack or RotationTrack or ScaleTrack:
                    if (state.Animate) ReadTrack(body, chunk, keys, state);
                    break;
            }
        }

        var parent = state.Root;
        if (parentId != NoNode && !state.Ids.TryGetValue(parentId, out parent!)) return;
        B3dNode node;
        if (name == "$$$DUMMY")
        {
            node = CreateNode(instance);
            parent.Children.Add(node);
            state.Parents[node] = parent;
        }
        else
        {
            if (!state.Names.Remove(name, out node!)) return;
            if (pivot != Vector3.Zero && node.Mesh is { } mesh)
                for (var i = 0; i < mesh.Vertices.Count; i++)
                    mesh.Vertices[i] = mesh.Vertices[i] with { Position = Add(mesh.Vertices[i].Position, -pivot) };
            // setParent keeps the local transform; setWorldTform then rebuilds it from the old world transform.
            var world = state.World(node);
            state.Parents[node].Children.Remove(node);
            parent.Children.Add(node);
            state.Parents[node] = parent;
            SetLocal(node, state.World(parent).Inverse().Multiply(world));
        }
        node.Keys.Clear();
        node.Keys.AddRange(keys);
        if (id != NoNode) state.Ids[id] = node;
    }

    // parseAnimKeys.
    private static void ReadTrack(Reader input, ushort type, List<B3dAnimationKey> keys, LoadState state)
    {
        input.ReadUInt16(); // Track flags.
        input.Skip(8);
        var count = input.ReadUInt16();
        input.Skip(2);
        var rotation = new B3dQuaternion(1, 0, 0, 0);
        for (var k = 0; k < count; k++)
        {
            var time = input.ReadInt32();
            var flags = input.ReadUInt16();
            for (var bit = 1; bit <= 16; bit <<= 1)
                if ((flags & bit) != 0) input.ReadSingle(); // Tension, continuity, bias, ease to, ease from.
            switch (type)
            {
                case PositionTrack:
                {
                    var position = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    if (state.Converts) position = state.Conversion.Apply(position);
                    if (time <= state.Length) keys.Add(new B3dAnimationKey(1, time, V(position), null, null));
                    break;
                }
                case RotationTrack:
                {
                    var angle = input.ReadSingle();
                    var axis = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    // Each 3DS rotation key is relative to the previous one.
                    if (axis.Length() > Epsilon)
                    {
                        if (state.Flip) angle = -angle;
                        if (state.Converts) axis = state.Conversion.ApplyMatrix(axis);
                        axis = Vector3.Normalize(axis) * MathF.Sin(angle / 2);
                        rotation = Normalize(Multiply(new B3dQuaternion(MathF.Cos(angle / 2), axis.X, axis.Y, axis.Z), rotation));
                    }
                    if (time <= state.Length) keys.Add(new B3dAnimationKey(4, time, null, null, rotation));
                    break;
                }
                default:
                {
                    var scale = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    if (state.Converts) scale = state.Conversion.ApplyMatrix(scale);
                    if (time <= state.Length) keys.Add(new B3dAnimationKey(2, time, null, V(scale), null));
                    break;
                }
            }
        }
    }

    private static B3dQuaternion Multiply(B3dQuaternion a, B3dQuaternion b)
    {
        // geom.h Quat::operator*: (w*q.w - v.q.v, q.v x v + q.v*w + v*q.w).
        var av = new Vector3(a.X, a.Y, a.Z);
        var bv = new Vector3(b.X, b.Y, b.Z);
        var v = Vector3.Cross(bv, av) + bv * a.W + av * b.W;
        return new B3dQuaternion(a.W * b.W - Vector3.Dot(av, bv), v.X, v.Y, v.Z);
    }

    private static B3dQuaternion Normalize(B3dQuaternion q)
    {
        var length = MathF.Sqrt(q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z);
        return new B3dQuaternion(q.W / length, q.X / length, q.Y / length, q.Z / length);
    }

    private static void SetLocal(B3dNode node, Xform t)
    {
        // Entity::setLocalTform: position, column lengths and matrixQuat of the matrix.
        node.Position = V(t.V);
        node.Scale = new B3dVector3(t.I.Length(), t.J.Length(), t.K.Length());
        node.Rotation = MatrixQuat(t.I, t.J, t.K);
    }

    // geom.h matrixQuat: orthogonalize, then read the quaternion from the rotation matrix.
    private static B3dQuaternion MatrixQuat(Vector3 i, Vector3 j, Vector3 k)
    {
        k = Vector3.Normalize(k);
        i = Vector3.Normalize(Vector3.Cross(j, k));
        j = Vector3.Cross(k, i);
        float t = i.X + j.Y + k.Z, w, x, y, z;
        if (t > Epsilon)
        {
            t = MathF.Sqrt(t + 1) * 2;
            x = (k.Y - j.Z) / t; y = (i.Z - k.X) / t; z = (j.X - i.Y) / t; w = t / 4;
        }
        else if (i.X > j.Y && i.X > k.Z)
        {
            t = MathF.Sqrt(i.X - j.Y - k.Z + 1) * 2;
            x = t / 4; y = (j.X + i.Y) / t; z = (i.Z + k.X) / t; w = (k.Y - j.Z) / t;
        }
        else if (j.Y > k.Z)
        {
            t = MathF.Sqrt(j.Y - k.Z - i.X + 1) * 2;
            x = (j.X + i.Y) / t; y = t / 4; z = (k.Y + j.Z) / t; w = (i.Z - k.X) / t;
        }
        else
        {
            t = MathF.Sqrt(k.Z - j.Y - i.X + 1) * 2;
            x = (i.Z + k.X) / t; y = (k.Y + j.Z) / t; z = t / 4; w = (j.X - i.Y) / t;
        }
        return new B3dQuaternion(w, x, y, z);
    }

    /// <summary>The source engine's Transform: matrix columns I, J, K and translation V.</summary>
    private readonly record struct Xform(Vector3 I, Vector3 J, Vector3 K, Vector3 V)
    {
        public static Xform Identity => new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Zero);
        public Vector3 ApplyMatrix(Vector3 p) => I * p.X + J * p.Y + K * p.Z;
        public Vector3 Apply(Vector3 p) => ApplyMatrix(p) + V;
        public Xform Multiply(Xform b) => new(ApplyMatrix(b.I), ApplyMatrix(b.J), ApplyMatrix(b.K), Apply(b.V));

        public Xform Inverse()
        {
            var m = new Matrix4x4(I.X, I.Y, I.Z, 0, J.X, J.Y, J.Z, 0, K.X, K.Y, K.Z, 0, V.X, V.Y, V.Z, 1);
            if (!Matrix4x4.Invert(m, out var r)) r = new Matrix4x4();
            return new(new(r.M11, r.M12, r.M13), new(r.M21, r.M22, r.M23), new(r.M31, r.M32, r.M33), new(r.M41, r.M42, r.M43));
        }

        // Entity::getLocalTform: Matrix(rotation) with each column scaled, then the position.
        public static Xform FromNode(B3dNode node)
        {
            var q = node.Rotation;
            float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z, xy = q.X * q.Y, xz = q.X * q.Z, yz = q.Y * q.Z;
            float wx = q.W * q.X, wy = q.W * q.Y, wz = q.W * q.Z;
            var i = new Vector3(1 - 2 * (yy + zz), 2 * (xy - wz), 2 * (xz + wy)) * node.Scale.X;
            var j = new Vector3(2 * (xy + wz), 1 - 2 * (xx + zz), 2 * (yz - wx)) * node.Scale.Y;
            var k = new Vector3(2 * (xz - wy), 2 * (yz + wx), 1 - 2 * (xx + yy)) * node.Scale.Z;
            return new(i, j, k, new(node.Position.X, node.Position.Y, node.Position.Z));
        }
    }

    private static Vector3 V(B3dVector3 v) => new(v.X, v.Y, v.Z);
    private static B3dVector3 V(Vector3 v) => new(v.X, v.Y, v.Z);
    private static B3dVector3 Add(B3dVector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    private static B3dNode CreateNode(string name) => new()
    {
        Name = name,
        Scale = new(1, 1, 1),
        Rotation = new(1, 0, 0, 0)
    };

    // parseTriMesh.
    private static void ReadMesh(Reader input, B3dNode node, LoadState state)
    {
        Vector3[] positions = [];
        float[][] uv = [];
        Reader? faces = null;
        var transform = Xform.Identity;
        while (input.TryReadChunk(out var id, out var body))
        {
            switch (id)
            {
                case Vertices:
                    positions = new Vector3[body.ReadUInt16()];
                    for (var i = 0; i < positions.Length; i++)
                    {
                        positions[i] = new Vector3(body.ReadSingle(), body.ReadSingle(), body.ReadSingle());
                        if (state.Converts) positions[i] = state.Conversion.Apply(positions[i]);
                    }
                    break;
                case Faces:
                    faces = body;
                    break;
                case Mapping:
                    uv = new float[body.ReadUInt16()][];
                    for (var i = 0; i < uv.Length; i++)
                        uv[i] = [body.ReadSingle(), 1 - body.ReadSingle()];
                    break;
                case MeshMatrix:
                    transform = new Xform(new(body.ReadSingle(), body.ReadSingle(), body.ReadSingle()),
                        new(body.ReadSingle(), body.ReadSingle(), body.ReadSingle()),
                        new(body.ReadSingle(), body.ReadSingle(), body.ReadSingle()),
                        new(body.ReadSingle(), body.ReadSingle(), body.ReadSingle()));
                    if (state.Converts) transform = state.Conversion.Multiply(transform).Multiply(state.Conversion.Inverse());
                    break;
            }
        }

        // The mesh takes TRMATRIX as its world transform, and its vertices move into that space by the full inverse.
        SetLocal(node, transform);
        var inverse = transform.Inverse();
        var mesh = new B3dMesh { BrushId = -1, TextureCoordinateSize = 2 };
        if (uv.Length > positions.Length)
            throw new InvalidDataException("3DS mesh has more UV pairs than vertices.");
        for (var i = 0; i < positions.Length; i++)
            mesh.Vertices.Add(new(V(inverse.Apply(positions[i])), null, null, i < uv.Length ? [uv[i], uv[i]] : []));
        if (faces is not null) ReadFaces(faces, mesh, state.Materials, state.Flip);
        node.Mesh = mesh;
    }

    private static void ReadFaces(Reader input, B3dMesh mesh, Dictionary<string, int> materials, bool flip)
    {
        var triangles = new B3dTriangle[input.ReadUInt16()];
        var brushIds = new int[triangles.Length];
        Array.Fill(brushIds, -1);
        for (var i = 0; i < triangles.Length; i++)
        {
            var a = input.ReadUInt16();
            var b = input.ReadUInt16();
            var c = input.ReadUInt16();
            input.ReadUInt16(); // Edge visibility flags.
            if (a >= mesh.Vertices.Count || b >= mesh.Vertices.Count || c >= mesh.Vertices.Count)
                throw new InvalidDataException("3DS triangle references a missing vertex.");
            // A mirroring loader conversion (the default Y/Z swap is one) reverses the winding.
            triangles[i] = flip ? new(a, c, b) : new(a, b, c);
        }

        while (input.TryReadChunk(out var id, out var group))
        {
            if (id != FaceMaterial) continue;
            var brushId = materials.GetValueOrDefault(group.ReadString(), -1);
            var count = group.ReadUInt16();
            for (var i = 0; i < count; i++)
            {
                var face = group.ReadUInt16();
                if (face >= triangles.Length)
                    throw new InvalidDataException("3DS material group references a missing triangle.");
                brushIds[face] = brushId;
            }
        }

        var groups = new Dictionary<int, B3dTriangleGroup>();
        for (var i = 0; i < triangles.Length; i++)
        {
            var brushId = brushIds[i];
            if (!groups.TryGetValue(brushId, out var group))
            {
                group = new B3dTriangleGroup(brushId);
                groups.Add(brushId, group);
                mesh.TriangleGroups.Add(group);
            }
            group.Triangles.Add(triangles[i]);
        }
    }

    private static B3dBrush ReadMaterial(Reader input, List<B3dTexture> textures)
    {
        var name = "";
        var filename = "";
        var color = new B3dColor(1, 1, 1, 1);
        while (input.TryReadChunk(out var id, out var body))
        {
            switch (id)
            {
                case MaterialName:
                    name = body.ReadString();
                    break;
                case Diffuse:
                    while (body.TryReadChunk(out var colorId, out var value))
                    {
                        if (colorId == 0x0010)
                            color = new(value.ReadSingle(), value.ReadSingle(), value.ReadSingle(), 1);
                        if (colorId == 0x0011)
                            color = new(value.ReadByte() / 255f, value.ReadByte() / 255f, value.ReadByte() / 255f, 1);
                    }
                    break;
                case TextureMap:
                    while (body.TryReadChunk(out var mapId, out var map))
                        if (mapId == MapFile) filename = map.ReadString();
                    break;
            }
        }

        if (name.Length == 0 || filename.Length == 0)
            return new(name, color, 0, 1, 0, []);
        var textureId = textures.Count;
        textures.Add(new(filename, 0, 2, new(0, 0), new(1, 1), 0));
        return new(name, new(1, 1, 1, 1), 0, 1, 0, [textureId]);
    }

    private sealed class Reader(ReadOnlyMemory<byte> bytes)
    {
        private int _position;

        public bool TryReadChunk(out ushort id, out Reader body)
        {
            id = 0;
            body = null!;
            if (_position == bytes.Length) return false;
            id = ReadUInt16();
            var size = BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(4).Span);
            if (size < 6 || size - 6 > bytes.Length - _position)
                throw new InvalidDataException($"3DS chunk 0x{id:x4} has an invalid length.");
            body = new Reader(ReadBytes((int)(size - 6)));
            return true;
        }

        public byte ReadByte() => ReadBytes(1).Span[0];
        public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(2).Span);
        public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(4).Span);
        public void Skip(int count) => ReadBytes(count);
        public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(ReadBytes(4).Span);

        public string ReadString()
        {
            var length = bytes.Span[_position..].IndexOf((byte)0);
            if (length < 0) throw new InvalidDataException("Unterminated string in 3DS chunk.");
            var value = Encoding.Latin1.GetString(ReadBytes(length).Span);
            _position++;
            return value;
        }

        private ReadOnlyMemory<byte> ReadBytes(int count)
        {
            if (count > bytes.Length - _position)
                throw new InvalidDataException("3DS data ends inside a chunk value.");
            var result = bytes.Slice(_position, count);
            _position += count;
            return result;
        }
    }
}
