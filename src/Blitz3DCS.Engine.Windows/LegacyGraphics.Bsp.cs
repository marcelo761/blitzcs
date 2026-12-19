using System.Numerics;
using System.Runtime.InteropServices;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Quake 3 BSP levels (blitz3d/q3bsprep.cpp). The level becomes a mesh entity with one surface per
/// texture/lightmap pair, built from the faces the BSP tree reaches, with curved patches subdivided once as the
/// original does. Lightmapped surfaces add the lightmap to point/spot lighting over the BSP ambient light and
/// multiply by the texture; the rest emit their vertex colour. Faces the original keeps only for collision
/// (flags 0x84) go to an invisible surface. Visibility clusters are not used for culling: everything is drawn.
/// </summary>
public static partial class LegacyGraphics
{
    private const int CondLight = 0x4000;
    private const int Emissive = 0x8000;
    private static readonly Dictionary<int, BspState> Bsps = [];

    private sealed class BspState
    {
        public readonly List<int> TextureHandles = [];
        public readonly List<int> LightMaps = [];
        public readonly List<(int Surface, int Texture, int LightMap)> Surfaces = [];
        public bool UseLightMaps;
        // Copies share the level data, as Q3BSPModel copies share their rep.
        public int References = 1;
    }

    public static int LoadBSP(string file, float gammaAdjust = 0, int parent = 0)
    {
        CheckThreadIfStarted();
        ArgumentNullException.ThrowIfNull(file);
        byte[] data;
        try { data = File.ReadAllBytes(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return 0; }
        var bsp = Q3Bsp.TryParse(data);
        if (bsp is null) return 0;

        var mesh = CreateMesh(parent);
        var state = new BspState();
        Bsps.Add(mesh, state);
        var directory = Path.GetDirectoryName(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file)) ?? string.Empty;
        foreach (var name in bsp.TextureNames) state.TextureHandles.Add(LoadBspTexture(name, directory));
        CreateBspLightMaps(bsp, gammaAdjust, state);

        foreach (var surface in bsp.Surfaces)
        {
            var handle = CreateSurface(mesh);
            foreach (var vertex in surface.Vertices)
            {
                var index = AddVertex(handle, vertex.Position.X, vertex.Position.Y, vertex.Position.Z, vertex.LightMapUv.X, vertex.LightMapUv.Y);
                VertexTexCoords(handle, index, vertex.TextureUv.X, vertex.TextureUv.Y, 1, 1);
                VertexNormal(handle, index, vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z);
                VertexColor(handle, index, vertex.Color.X, vertex.Color.Y, vertex.Color.Z);
            }
            for (var index = 0; index < surface.Triangles.Count; index += 3)
                AddTriangle(handle, surface.Triangles[index], surface.Triangles[index + 1], surface.Triangles[index + 2]);
            state.Surfaces.Add((handle, surface.Texture, surface.LightMap));
        }
        if (bsp.CollisionTriangles.Count > 0)
        {
            var hidden = CreateSurface(mesh);
            foreach (var position in bsp.CollisionVertices) AddVertex(hidden, position.X, position.Y, position.Z);
            for (var index = 0; index < bsp.CollisionTriangles.Count; index += 3)
                AddTriangle(hidden, bsp.CollisionTriangles[index], bsp.CollisionTriangles[index + 1], bsp.CollisionTriangles[index + 2]);
            var material = Surfaces[hidden].Material;
            material.Color = new Vector4(1, 1, 1, 0);
        }
        ApplyBspLighting(state, lightMaps: true);
        return mesh;
    }

    public static void BSPLighting(int bsp, int useLightMaps)
    {
        CheckThreadIfStarted();
        ApplyBspLighting(GetBsp(bsp), useLightMaps != 0);
    }

    public static void BSPAmbientLight(int bsp, float red, float green, float blue)
    {
        CheckThreadIfStarted();
        _ = GetBsp(bsp);
        GetMesh(bsp).Material.ConditionalAmbient = new Vector3(red, green, blue) / 255f;
    }

    private static BspState GetBsp(int entity) => Bsps.TryGetValue(entity, out var state)
        ? state : throw new InvalidOperationException("Entity is not a BSP Model");

    private static void ForgetBsp(int entity)
    {
        if (!Bsps.Remove(entity, out var state) || --state.References > 0) return;
        foreach (var texture in state.TextureHandles.Concat(state.LightMaps))
            if (texture != 0 && Textures.ContainsKey(texture)) FreeTexture(texture);
    }

    private static int LoadBspTexture(string name, string directory)
    {
        // CachedTexture looks beside the level as well as at the name itself.
        foreach (var extension in (ReadOnlySpan<string>)[".tga", ".jpg", ".png", ".dds"])
        {
            foreach (var candidate in (ReadOnlySpan<string>)[name + extension, Path.Combine(directory, name + extension),
                         Path.Combine(directory, Path.GetFileName(name) + extension)])
            {
                if (!File.Exists(Blitz3DCS.Runtime.LegacyFiles.AssetPath(candidate))) continue;
                var texture = LoadTexture(candidate, 1);
                if (texture == 0) continue;
                // Texture::setFlags(1) is TEX_COORDS2: level textures use the second coordinate set.
                TextureCoords(texture, 1);
                return texture;
            }
        }
        return 0;
    }

    private static void CreateBspLightMaps(Q3Bsp bsp, float gammaAdjust, BspState state)
    {
        Span<byte> adjust = stackalloc byte[256];
        for (var level = 0; level < 256; level++)
            adjust[level] = (byte)Math.Clamp((int)(MathF.Pow(level / 255f, 1 - gammaAdjust) * 255f), 0, 255);
        var pixels = new byte[128 * 128 * 4];
        foreach (var lightMap in bsp.LightMaps)
        {
            for (var index = 0; index < 128 * 128; index++)
            {
                pixels[index * 4] = adjust[lightMap[index * 3]];
                pixels[index * 4 + 1] = adjust[lightMap[index * 3 + 1]];
                pixels[index * 4 + 2] = adjust[lightMap[index * 3 + 2]];
                pixels[index * 4 + 3] = 255;
            }
            var texture = CreateTexture(128, 128, 1 + 8 + 16 + 32);
            RequireRenderer().UpdateTexturePixels(GetTexture(texture).Frames[0].Resource, 0, 0, 128, 128, pixels);
            TextureBlend(texture, 3);
            state.LightMaps.Add(texture);
        }
    }

    // Q3BSPRep::setLighting.
    private static void ApplyBspLighting(BspState state, bool lightMaps)
    {
        state.UseLightMaps = lightMaps;
        foreach (var (surface, textureIndex, lightMapIndex) in state.Surfaces)
        {
            var texture = textureIndex >= 0 && textureIndex < state.TextureHandles.Count ? state.TextureHandles[textureIndex] : 0;
            var lightMap = lightMapIndex >= 0 && lightMapIndex < state.LightMaps.Count ? state.LightMaps[lightMapIndex] : 0;
            var material = Surfaces[surface].Material;
            if (lightMaps && lightMapIndex >= 0)
            {
                material.Effects = CondLight;
                SetSurfaceLayer(material, 0, lightMap);
                SetSurfaceLayer(material, 1, texture);
            }
            else
            {
                material.Effects = CondLight | Emissive;
                SetSurfaceLayer(material, 0, texture);
                SetSurfaceLayer(material, 1, 0);
            }
        }
    }

    private static void SetSurfaceLayer(EntityMaterial material, int index, int texture)
    {
        var binding = texture == 0 ? null : AcquireTextureBinding(texture);
        var previous = material.Textures[index];
        material.Textures[index] = binding;
        material.UpdateLayer(index);
        previous?.Dispose();
    }

    /// <summary>The parts of a Quake 3 BSP (version 46) file that Blitz3D builds a level from.</summary>
    internal sealed class Q3Bsp
    {
        internal readonly record struct Vertex(Vector3 Position, Vector2 TextureUv, Vector2 LightMapUv, Vector3 Normal, Vector3 Color);

        internal sealed class Surface(int texture, int lightMap)
        {
            public int Texture { get; } = texture;
            public int LightMap { get; } = lightMap;
            public List<Vertex> Vertices { get; } = [];
            public List<int> Triangles { get; } = [];
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct RawVertex
        {
            public Vector3 Coords;
            public float U, V, LightMapU, LightMapV;
            public Vector3 Normal;
            public byte R, G, B, A;
        }

        public List<string> TextureNames { get; } = [];
        public List<byte[]> LightMaps { get; } = [];
        public List<Surface> Surfaces { get; } = [];
        public List<Vector3> CollisionVertices { get; } = [];
        public List<int> CollisionTriangles { get; } = [];

        private readonly byte[] _data;
        private readonly (int Offset, int Length)[] _lumps = new (int, int)[17];
        private readonly Dictionary<(int Texture, int LightMap), Surface> _surfaceByKey = [];
        private readonly Dictionary<int, bool> _visitedFaces = [];
        private readonly Dictionary<int, int> _collisionVertexMap = [];

        private Q3Bsp(byte[] data) => _data = data;

        /// <summary>Blitz3D's coordinate change from Quake 3 space: (x, y, z) becomes (-y, z, x).</summary>
        private static Vector3 Convert(Vector3 v) => new(-v.Y, v.Z, v.X);

        public static Q3Bsp? TryParse(byte[] data)
        {
            if (data.Length < 8 + 17 * 8) return null;
            if (BitConverter.ToUInt32(data, 0) != 0x50534249 || BitConverter.ToInt32(data, 4) != 0x2e) return null;
            var bsp = new Q3Bsp(data);
            for (var lump = 0; lump < 17; lump++)
            {
                var offset = BitConverter.ToInt32(data, 8 + lump * 8);
                var length = BitConverter.ToInt32(data, 12 + lump * 8);
                if (offset < 0 || length < 0 || (long)offset + length > data.Length) return null;
                bsp._lumps[lump] = (offset, length);
            }
            if (bsp.Count(3, 36) == 0) return null;
            try
            {
                for (var index = 0; index < bsp.Count(1, 72); index++)
                {
                    var name = bsp.Lump(1).Slice(index * 72, 64);
                    var end = name.IndexOf((byte)0);
                    bsp.TextureNames.Add(System.Text.Encoding.Latin1.GetString(end < 0 ? name : name[..end]));
                }
                bsp.Node(0);
                for (var index = 0; index < bsp.Count(14, 128 * 128 * 3); index++)
                    bsp.LightMaps.Add(bsp.Lump(14).Slice(index * 128 * 128 * 3, 128 * 128 * 3).ToArray());
            }
            catch (ArgumentOutOfRangeException) { return null; }
            return bsp;
        }

        private ReadOnlySpan<byte> Lump(int index) => _data.AsSpan(_lumps[index].Offset, _lumps[index].Length);
        private int Count(int lump, int size) => _lumps[lump].Length / size;
        private int Int(int lump, int index) => MemoryMarshal.Read<int>(Lump(lump)[(index * 4)..]);
        private int Field(int lump, int size, int record, int field) => MemoryMarshal.Read<int>(Lump(lump).Slice(record * size + field * 4, 4));

        private RawVertex ReadVertex(int index) => MemoryMarshal.Read<RawVertex>(Lump(10).Slice(index * 44, 44));

        private void Node(int index)
        {
            for (var child = 0; child < 2; child++)
            {
                var next = Field(3, 36, index, 1 + child);
                if (next >= 0) Node(next);
                else Leaf(-next - 1);
            }
        }

        private void Leaf(int index)
        {
            var first = Field(4, 48, index, 8);
            var count = Field(4, 48, index, 9);
            for (var k = 0; k < count; k++)
            {
                var faceIndex = Int(5, first + k);
                if (_visitedFaces.ContainsKey(faceIndex)) continue;
                var type = Field(13, 104, faceIndex, 2);
                var meshVertCount = Field(13, 104, faceIndex, 6);
                if (type is 1 or 3)
                {
                    if (meshVertCount == 0 || meshVertCount % 3 != 0) continue;
                }
                else if (type != 2) continue;
                var texture = Field(13, 104, faceIndex, 0);
                var draw = true;
                if (texture >= 0)
                {
                    var contents = Field(1, 72, texture, 17);
                    if ((contents & 1) == 0) continue;
                    if ((Field(1, 72, texture, 16) & 0x84) != 0) draw = false;
                }
                _visitedFaces[faceIndex] = draw;
                var surface = draw ? SurfaceFor(texture, Field(13, 104, faceIndex, 7)) : null;
                if (type == 2) PatchFace(faceIndex, surface);
                else MeshFace(faceIndex, surface);
            }
        }

        private Surface SurfaceFor(int texture, int lightMap)
        {
            if (_surfaceByKey.TryGetValue((texture, lightMap), out var surface)) return surface;
            surface = new Surface(texture, lightMap);
            _surfaceByKey.Add((texture, lightMap), surface);
            Surfaces.Add(surface);
            return surface;
        }

        private static Vertex ToVertex(RawVertex raw) => new(Convert(raw.Coords), new Vector2(raw.U, raw.V),
            new Vector2(raw.LightMapU, raw.LightMapV), Convert(raw.Normal), new Vector3(raw.R, raw.G, raw.B));

        private void MeshFace(int faceIndex, Surface? surface)
        {
            var firstVertex = Field(13, 104, faceIndex, 3);
            var firstMeshVert = Field(13, 104, faceIndex, 5);
            var count = Field(13, 104, faceIndex, 6);
            var map = new Dictionary<int, int>();
            for (var k = 0; k < count; k++)
            {
                var vertex = Int(11, firstMeshVert + k) + firstVertex;
                if (surface is null)
                {
                    CollisionTriangles.Add(CollisionVertex(vertex));
                    continue;
                }
                if (!map.TryGetValue(vertex, out var local))
                {
                    local = surface.Vertices.Count;
                    map.Add(vertex, local);
                    surface.Vertices.Add(ToVertex(ReadVertex(vertex)));
                }
                surface.Triangles.Add(local);
            }
        }

        private int CollisionVertex(int vertex)
        {
            if (_collisionVertexMap.TryGetValue(vertex, out var local)) return local;
            local = CollisionVertices.Count;
            CollisionVertices.Add(Convert(ReadVertex(vertex).Coords));
            _collisionVertexMap.Add(vertex, local);
            return local;
        }

        private void PatchFace(int faceIndex, Surface? surface)
        {
            var firstVertex = Field(13, 104, faceIndex, 3);
            var patchX = Field(13, 104, faceIndex, 24);
            var patchY = Field(13, 104, faceIndex, 25);
            if (patchX < 3 || patchY < 3) return;
            // Drawn patches are subdivided at level 1; collision-only patches at level 0, as patchFace does.
            var level = surface is null ? 0 : 1;
            var step = 1 << level;
            var sizeX = (patchX - 1) * step + 1;
            var sizeY = (patchY - 1) * step + 1;
            var vertices = new RawVertex[sizeX * sizeY];
            var source = firstVertex;
            for (var y = 0; y < sizeY; y += step)
                for (var x = 0; x < sizeX; x += step)
                    vertices[y * sizeX + x] = ReadVertex(source++);
            for (var y = 0; y < sizeY; y += step)
                for (var x = 0; x < sizeX - 1; x += step * 2)
                    Subdivide(vertices, level, y * sizeX + x, step);
            for (var x = 0; x < sizeX; x++)
                for (var y = 0; y < sizeY - 1; y += step * 2)
                    Subdivide(vertices, level, y * sizeX + x, sizeX * step);

            int baseIndex;
            if (surface is null)
            {
                baseIndex = CollisionVertices.Count;
                foreach (var vertex in vertices) CollisionVertices.Add(Convert(vertex.Coords));
            }
            else
            {
                baseIndex = surface.Vertices.Count;
                foreach (var vertex in vertices) surface.Vertices.Add(ToVertex(vertex));
            }
            var triangles = surface?.Triangles ?? CollisionTriangles;
            for (var y = 0; y < sizeY - 1; y++)
            {
                var n = y * sizeX + baseIndex;
                for (var x = 0; x < sizeX - 1; ++n, ++x)
                {
                    triangles.Add(n); triangles.Add(n + sizeX); triangles.Add(n + 1);
                    triangles.Add(n + sizeX + 1); triangles.Add(n + 1); triangles.Add(n + sizeX);
                }
            }
        }

        private static RawVertex Average(in RawVertex a, in RawVertex b) => new()
        {
            Coords = (a.Coords + b.Coords) * .5f,
            Normal = (a.Normal + b.Normal) * .5f,
            U = (a.U + b.U) * .5f,
            V = (a.V + b.V) * .5f,
            LightMapU = (a.LightMapU + b.LightMapU) * .5f,
            LightMapV = (a.LightMapV + b.LightMapV) * .5f,
            R = (byte)((a.R + b.R + 1) / 2),
            G = (byte)((a.G + b.G + 1) / 2),
            B = (byte)((a.B + b.B + 1) / 2),
            A = (byte)((a.A + b.A + 1) / 2)
        };

        // q3bsprep.cpp subdivide: evaluates the quadratic patch by repeated midpoint averaging.
        private static void Subdivide(RawVertex[] vertices, int level, int index, int step)
        {
            if (level == 0)
            {
                var first = Average(vertices[index], vertices[index + step]);
                var second = Average(vertices[index + step], vertices[index + step * 2]);
                vertices[index + step] = Average(first, second);
                return;
            }
            vertices[index + step / 2] = Average(vertices[index], vertices[index + step]);
            vertices[index + step + step / 2] = Average(vertices[index + step], vertices[index + step * 2]);
            vertices[index + step] = Average(vertices[index + step / 2], vertices[index + step + step / 2]);
            Subdivide(vertices, level - 1, index, step / 2);
            Subdivide(vertices, level - 1, index + step, step / 2);
        }
    }
}
