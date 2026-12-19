using System.Buffers.Binary;
using System.Text;

namespace Blitz3DCS.Engine;

/// <summary>Reads the static geometry and materials of a 3D Studio mesh.</summary>
public static class ThreeDsModelLoader
{
    private const ushort Main = 0x4d4d, Scene = 0x3d3d, Object = 0x4000, TriangleMesh = 0x4100;
    private const ushort Vertices = 0x4110, Faces = 0x4120, FaceMaterial = 0x4130, Mapping = 0x4140;
    private const ushort Material = 0xafff, MaterialName = 0xa000, Diffuse = 0xa020, TextureMap = 0xa200, MapFile = 0xa300;

    /// <summary>Loads with the default 3DS conversion, which swaps Y and Z like Blitz3D.</summary>
    public static B3dModel Load(Stream stream) => Load(stream, LoaderConversion.SwapYZ);

    /// <summary>Loads and applies a LoaderMatrix conversion to the file's own coordinates.</summary>
    public static B3dModel Load(Stream stream, LoaderConversion conversion) => ModelConversion.Apply(LoadFileSpace(stream), conversion);

    private static B3dModel LoadFileSpace(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var input = new Reader(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
        if (!input.TryReadChunk(out var id, out var main) || id != Main)
            throw new InvalidDataException("Missing 3DS main chunk.");

        var objects = new List<Reader>();
        var textures = new List<B3dTexture>();
        var brushes = new List<B3dBrush>();
        var materialIds = new Dictionary<string, int>(StringComparer.Ordinal);
        while (main.TryReadChunk(out id, out var scene))
        {
            if (id != Scene) continue;
            while (scene.TryReadChunk(out var childId, out var child))
            {
                if (childId == Object) objects.Add(child);
                if (childId != Material) continue;
                var brush = ReadMaterial(child, textures);
                if (brush.Name.Length == 0) continue;
                materialIds[brush.Name] = brushes.Count;
                brushes.Add(brush);
            }
        }

        var root = CreateNode("");
        foreach (var obj in objects)
        {
            var name = obj.ReadString();
            while (obj.TryReadChunk(out id, out var mesh))
            {
                if (id != TriangleMesh) continue;
                var node = CreateNode(name);
                node.Mesh = ReadMesh(mesh, materialIds);
                root.Children.Add(node);
            }
        }
        return new B3dModel(0, root, textures, brushes, null, null);
    }

    private static B3dNode CreateNode(string name) => new()
    {
        Name = name,
        Scale = new(1, 1, 1),
        Rotation = new(1, 0, 0, 0)
    };

    private static B3dMesh ReadMesh(Reader input, Dictionary<string, int> materials)
    {
        B3dVector3[] positions = [];
        float[][] uv = [];
        Reader? faces = null;
        while (input.TryReadChunk(out var id, out var body))
        {
            switch (id)
            {
                case Vertices:
                    positions = new B3dVector3[body.ReadUInt16()];
                    for (var i = 0; i < positions.Length; i++)
                    {
                        var x = body.ReadSingle();
                        var y = body.ReadSingle();
                        var z = body.ReadSingle();
                        positions[i] = new(x, y, z);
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
                // The vertices are in world space. In the original static loader
                // the inverse local mesh matrix and the collapse transform cancel.
            }
        }

        var mesh = new B3dMesh { BrushId = -1, TextureCoordinateSize = 2 };
        if (uv.Length > positions.Length)
            throw new InvalidDataException("3DS mesh has more UV pairs than vertices.");
        for (var i = 0; i < positions.Length; i++)
            mesh.Vertices.Add(new(positions[i], null, null, i < uv.Length ? [uv[i], uv[i]] : []));
        if (faces is not null) ReadFaces(faces, mesh, materials);
        return mesh;
    }

    private static void ReadFaces(Reader input, B3dMesh mesh, Dictionary<string, int> materials)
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
            // The loader conversion reverses this winding when it mirrors the axes (the default Y/Z swap does).
            triangles[i] = new(a, b, c);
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
