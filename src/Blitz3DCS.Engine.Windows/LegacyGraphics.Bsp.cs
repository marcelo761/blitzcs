using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Quake 3 BSP levels (blitz3d/q3bsprep.cpp). The level becomes a mesh entity with one surface per
/// texture/lightmap pair, built from the faces the BSP tree reaches, with curved patches subdivided once as the
/// original does. Lightmapped surfaces add the lightmap to point/spot lighting over the BSP ambient light and
/// multiply by the texture; the rest emit their vertex colour. Collision uses the original MeshCollider triangles
/// (every face, solid patches at level 0). Each frame draws only the faces of leaves the eye's cluster can see and
/// the frustum touches, in Q3BSPRep::render's front-to-back order.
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
        /// <summary>Tree, leaves, faces and cluster visibility used to cull faces like Q3BSPRep::render.</summary>
        public Q3Bsp? Tree;
        /// <summary>Per drawing entity (copies share the level), per surface: the faces that passed its last cull.</summary>
        public readonly Dictionary<int, BspSurfaceView[]> Views = [];
        public bool[] FaceMarks = [];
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
        // Q3BSPRep::createCollider: one MeshCollider whose triangles all report surface 0 and index 0.
        var collision = new SceneCollisionTriangle[bsp.CollisionTriangles.Count];
        for (var index = 0; index < collision.Length; index++)
        {
            var (a, b, c) = bsp.CollisionTriangles[index];
            collision[index] = new SceneCollisionTriangle(new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z), new(c.X, c.Y, c.Z), 0, 0);
        }
        MeshEntities[mesh].Geometry.FixedCollisionTriangles = collision;
        state.Tree = bsp;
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
        // Q3BSPRep::setAmbient feeds gxScene::setAmbient2, which packs the colour like AmbientLight.
        GetMesh(bsp).Material.ConditionalAmbient = LegacyPackedColor(red, green, blue);
    }

    private static BspState GetBsp(int entity) => Bsps.TryGetValue(entity, out var state)
        ? state : throw new InvalidOperationException("Entity is not a BSP Model");

    private static void ForgetBsp(int entity)
    {
        if (!Bsps.Remove(entity, out var state)) return;
        if (state.Views.Remove(entity, out var views))
            foreach (var view in views) view.Mesh?.Dispose();
        if (--state.References > 0) return;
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
    private static readonly List<uint> BspIndexScratch = [];

    private static void CloseBspGpuMeshes()
    {
        foreach (var state in Bsps.Values)
            foreach (var views in state.Views.Values)
                foreach (var view in views) { view.Mesh?.Dispose(); view.Mesh = null; }
    }

    /// <summary>
    /// Q3BSPRep::render: finds the cluster holding the eye, then walks the tree front to back, skipping nodes and
    /// leaves outside the frustum and leaves whose cluster the eye's cluster cannot see. Returns the surfaces in the
    /// order their first visible face was reached; each surface's view lists its visible faces' indices in that order.
    /// Returns null for an entity that is not a BSP level.
    /// </summary>
    private static List<int>? CullBsp(int entity, IReadOnlyList<SurfaceState> surfaces, Matrix4x4 modelWorld,
        Matrix4x4 cameraWorld, Matrix4x4 modelViewProjection)
    {
        if (!Bsps.TryGetValue(entity, out var state) || state.Tree is not { Nodes.Count: > 0 } tree) return null;
        if (!state.Views.TryGetValue(entity, out var views))
        {
            views = new BspSurfaceView[tree.Surfaces.Count];
            for (var index = 0; index < views.Length; index++) views[index] = new BspSurfaceView();
            state.Views.Add(entity, views);
        }
        if (state.FaceMarks.Length < tree.Faces.Count) state.FaceMarks = new bool[tree.Faces.Count];
        foreach (var view in views) view.Faces.Clear();

        var eye = Matrix4x4.Invert(modelWorld, out var inverse)
            ? Vector3.Transform(new Vector3(cameraWorld.M41, cameraWorld.M42, cameraWorld.M43), inverse) : default;
        Span<Vector4> planes = stackalloc Vector4[6];
        ref readonly var m = ref modelViewProjection;
        var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
        var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var z = new Vector4(m.M13, m.M23, m.M33, m.M43);
        planes[0] = z; planes[1] = w - z; planes[2] = w + x; planes[3] = w - x; planes[4] = w + y; planes[5] = w - y;

        // Q3BSPRep::vis.
        var cluster = -1;
        for (var node = 0; ;)
        {
            var current = tree.Nodes[node];
            var child = Vector3.Dot(current.Normal, eye) + current.D < 0 ? current.Back : current.Front;
            if (child >= 0) { node = child; continue; }
            cluster = tree.Leaves[-1 - child].Cluster;
            break;
        }

        var order = new List<int>();
        var marks = state.FaceMarks;
        Visit(0, 0x3f, planes);
        foreach (var surface in order)
            foreach (var face in views[surface].Faces) marks[face] = false;

        foreach (var surface in order)
        {
            var view = views[surface];
            var indices = surfaces[surface].Indices;
            BspIndexScratch.Clear();
            foreach (var face in view.Faces)
            {
                var range = tree.Faces[face];
                if (range.FirstIndex + range.IndexCount > indices.Count) continue;
                for (var index = 0; index < range.IndexCount; index++) BspIndexScratch.Add(indices[range.FirstIndex + index]);
            }
            if (view.Indices.SequenceEqual(BspIndexScratch)) continue;
            view.Indices.Clear();
            view.Indices.AddRange(BspIndexScratch);
            view.IndicesDirty = true;
        }
        order.RemoveAll(surface => views[surface].Indices.Count == 0);
        return order;

        void Visit(int child, int clip, Span<Vector4> frustum)
        {
            if (child >= 0)
            {
                var node = tree.Nodes[child];
                if (clip != 0 && !Cull(node.Minimum, node.Maximum, ref clip, frustum)) return;
                var near = Vector3.Dot(node.Normal, eye) + node.D < 0 ? node.Back : node.Front;
                Visit(near, clip, frustum);
                Visit(near == node.Front ? node.Back : node.Front, clip, frustum);
                return;
            }
            var leaf = tree.Leaves[-1 - child];
            if (leaf.Cluster < 0) return;
            if (cluster >= 0 && tree.VisibilityRowSize > 0)
            {
                var offset = (long)leaf.Cluster * tree.VisibilityRowSize + (cluster >> 3);
                if (offset < tree.Visibility.Length && (tree.Visibility[offset] & (1 << (cluster & 7))) == 0) return;
            }
            if (clip != 0 && !Cull(leaf.Minimum, leaf.Maximum, ref clip, frustum)) return;
            foreach (var face in leaf.Faces)
            {
                if (marks[face]) continue;
                marks[face] = true;
                var surface = tree.Faces[face].Surface;
                if (views[surface].Faces.Count == 0) order.Add(surface);
                views[surface].Faces.Add(face);
            }
        }

        // q3bsprep.cpp cull: a box with no corner inside a plane is culled; a box inside a plane stops testing it.
        static bool Cull(Vector3 minimum, Vector3 maximum, ref int clip, Span<Vector4> frustum)
        {
            for (var plane = 0; plane < 6; plane++)
            {
                var mask = 1 << plane;
                if ((clip & mask) == 0) continue;
                var p = frustum[plane];
                var inside = 0;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3((corner & 1) == 0 ? minimum.X : maximum.X,
                        (corner & 2) == 0 ? minimum.Y : maximum.Y, (corner & 4) == 0 ? minimum.Z : maximum.Z);
                    if (p.X * point.X + p.Y * point.Y + p.Z * point.Z + p.W >= 0) inside++;
                }
                if (inside == 0) return false;
                if (inside == 8) clip &= ~mask;
            }
            return true;
        }
    }

    private static D3D11Mesh BspGpuMesh(D3D11Renderer renderer, SurfaceState surface, BspSurfaceView view)
    {
        if (view.Mesh is null || view.SourceVersion != surface.Version || view.SourceVertexCount != surface.Vertices.Count)
        {
            view.Mesh?.Dispose();
            view.Mesh = renderer.CreateResizableMesh(CollectionsMarshal.AsSpan(surface.Vertices), CollectionsMarshal.AsSpan(surface.Indices),
                surface.Vertices.Count, (uint)surface.Indices.Count);
            view.SourceVersion = surface.Version;
            view.SourceVertexCount = surface.Vertices.Count;
            view.IndicesDirty = true;
        }
        if (view.IndicesDirty)
        {
            renderer.UpdateResizableMeshIndices(view.Mesh, CollectionsMarshal.AsSpan(view.Indices));
            view.IndicesDirty = false;
        }
        return view.Mesh;
    }

    private sealed class BspSurfaceView
    {
        public readonly List<uint> Indices = [];
        public readonly List<int> Faces = [];
        public D3D11Mesh? Mesh;
        public long SourceVersion = -1;
        public int SourceVertexCount = -1;
        public bool IndicesDirty = true;
        public uint UploadedCount;
    }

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

        /// <summary>A drawn face: its index range in <see cref="Surfaces"/>[Surface].Triangles (Q3BSPFace).</summary>
        internal readonly record struct Face(int Surface, int FirstIndex, int IndexCount);

        /// <summary>A tree node (Q3BSPNode): plane n.v + d, its box, and children (node index, or -1 - leaf index).</summary>
        internal readonly record struct TreeNode(Vector3 Normal, float D, Vector3 Minimum, Vector3 Maximum, int Front, int Back);

        /// <summary>A leaf (Q3BSPLeaf): visibility cluster, box and the drawn faces it lists.</summary>
        internal sealed record LeafNode(int Cluster, Vector3 Minimum, Vector3 Maximum, int[] Faces);

        public List<string> TextureNames { get; } = [];
        public List<byte[]> LightMaps { get; } = [];
        public List<Surface> Surfaces { get; } = [];
        public List<Face> Faces { get; } = [];
        public List<TreeNode> Nodes { get; } = [];
        public List<LeafNode> Leaves { get; } = [];
        /// <summary>Cluster visibility rows (lump 16), or empty when the file has none.</summary>
        public byte[] Visibility { get; private set; } = [];
        public int VisibilityRowSize { get; private set; }
        /// <summary>MeshCollider triangles in the original order: every face, solid patches at subdivision level 0.</summary>
        public List<(Vector3 A, Vector3 B, Vector3 C)> CollisionTriangles { get; } = [];

        private readonly byte[] _data;
        private readonly (int Offset, int Length)[] _lumps = new (int, int)[17];
        private readonly Dictionary<(int Texture, int LightMap), Surface> _surfaceByKey = [];
        /// <summary>q3face_map: drawn faces already built, by file face index.</summary>
        private readonly Dictionary<int, int> _drawnFaces = [];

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
                bsp.ReadVisibility();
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

        private static (Vector3 Minimum, Vector3 Maximum) Box(ReadOnlySpan<byte> record, int field)
        {
            var a = Convert(new Vector3(MemoryMarshal.Read<int>(record[(field * 4)..]), MemoryMarshal.Read<int>(record[(field * 4 + 4)..]),
                MemoryMarshal.Read<int>(record[(field * 4 + 8)..])));
            var b = Convert(new Vector3(MemoryMarshal.Read<int>(record[(field * 4 + 12)..]), MemoryMarshal.Read<int>(record[(field * 4 + 16)..]),
                MemoryMarshal.Read<int>(record[(field * 4 + 20)..])));
            return (Vector3.Min(a, b), Vector3.Max(a, b));
        }

        // Q3BSPRep::createNode: children[0] is built before children[1].
        private int Node(int index)
        {
            var record = Lump(3).Slice(index * 36, 36);
            var plane = Lump(2).Slice(MemoryMarshal.Read<int>(record) * 16, 16);
            var normal = Convert(MemoryMarshal.Read<Vector3>(plane));
            var distance = MemoryMarshal.Read<float>(plane[12..]);
            var (minimum, maximum) = Box(record, 3);
            var slot = Nodes.Count;
            Nodes.Add(default);
            Span<int> children = stackalloc int[2];
            for (var child = 0; child < 2; child++)
            {
                var next = Field(3, 36, index, 1 + child);
                children[child] = next >= 0 ? Node(next) : -1 - Leaf(-next - 1);
            }
            Nodes[slot] = new TreeNode(normal, -distance, minimum, maximum, children[0], children[1]);
            return slot;
        }

        // Q3BSPRep::createLeaf.
        private int Leaf(int index)
        {
            var record = Lump(4).Slice(index * 48, 48);
            var cluster = MemoryMarshal.Read<int>(record);
            var (minimum, maximum) = Box(record, 2);
            var first = Field(4, 48, index, 8);
            var count = Field(4, 48, index, 9);
            var faces = new List<int>();
            for (var k = 0; k < count; k++)
            {
                var faceIndex = Int(5, first + k);
                if (_drawnFaces.TryGetValue(faceIndex, out var drawn)) { faces.Add(drawn); continue; }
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
                // Only drawn faces enter q3face_map: a collision-only face is rebuilt for every leaf listing it.
                Surface? surface = null;
                var firstIndex = 0;
                if (draw)
                {
                    surface = SurfaceFor(texture, Field(13, 104, faceIndex, 7));
                    firstIndex = surface.Triangles.Count;
                }
                if (type == 2) PatchFace(faceIndex, surface);
                else MeshFace(faceIndex, surface);
                if (surface is null) continue;
                var face = Faces.Count;
                Faces.Add(new Face(Surfaces.IndexOf(surface), firstIndex, surface.Triangles.Count - firstIndex));
                _drawnFaces.Add(faceIndex, face);
                faces.Add(face);
            }
            Leaves.Add(new LeafNode(cluster, minimum, maximum, [.. faces]));
            return Leaves.Count - 1;
        }

        // Q3BSPRep::createVis: n_vecs rows of vis_sz bytes.
        private void ReadVisibility()
        {
            var lump = Lump(16);
            if (lump.Length < 8) return;
            var rows = MemoryMarshal.Read<int>(lump);
            var size = MemoryMarshal.Read<int>(lump[4..]);
            if (rows <= 0 || size <= 0 || (long)rows * size > lump.Length - 8) return;
            Visibility = lump.Slice(8, rows * size).ToArray();
            VisibilityRowSize = size;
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

        // meshFace: drawn triangles go to the surface; every triangle is also solid.
        private void MeshFace(int faceIndex, Surface? surface)
        {
            var firstVertex = Field(13, 104, faceIndex, 3);
            var firstMeshVert = Field(13, 104, faceIndex, 5);
            var count = Field(13, 104, faceIndex, 6);
            var map = new Dictionary<int, int>();
            Span<Vector3> corners = stackalloc Vector3[3];
            for (var k = 0; k < count; k++)
            {
                var vertex = Int(11, firstMeshVert + k) + firstVertex;
                corners[k % 3] = Convert(ReadVertex(vertex).Coords);
                if (k % 3 == 2) CollisionTriangles.Add((corners[0], corners[1], corners[2]));
                if (surface is null) continue;
                if (!map.TryGetValue(vertex, out var local))
                {
                    local = surface.Vertices.Count;
                    map.Add(vertex, local);
                    surface.Vertices.Add(ToVertex(ReadVertex(vertex)));
                }
                surface.Triangles.Add(local);
            }
        }

        // patchFace: a drawn patch is subdivided at level 1; its solid copy is always built at level 0.
        private void PatchFace(int faceIndex, Surface? surface)
        {
            var patchX = Field(13, 104, faceIndex, 24);
            var patchY = Field(13, 104, faceIndex, 25);
            if (patchX < 3 || patchY < 3) return;
            if (surface is not null)
            {
                var (vertices, sizeX, sizeY) = Patch(faceIndex, 1);
                var baseIndex = surface.Vertices.Count;
                foreach (var vertex in vertices) surface.Vertices.Add(ToVertex(vertex));
                for (var y = 0; y < sizeY - 1; y++)
                {
                    var n = y * sizeX + baseIndex;
                    for (var x = 0; x < sizeX - 1; ++n, ++x)
                    {
                        surface.Triangles.Add(n); surface.Triangles.Add(n + sizeX); surface.Triangles.Add(n + 1);
                        surface.Triangles.Add(n + sizeX + 1); surface.Triangles.Add(n + 1); surface.Triangles.Add(n + sizeX);
                    }
                }
            }
            var (solid, solidX, solidY) = Patch(faceIndex, 0);
            for (var y = 0; y < solidY - 1; y++)
            {
                var n = y * solidX;
                for (var x = 0; x < solidX - 1; ++n, ++x)
                {
                    CollisionTriangles.Add((Convert(solid[n].Coords), Convert(solid[n + solidX].Coords), Convert(solid[n + 1].Coords)));
                    CollisionTriangles.Add((Convert(solid[n + solidX + 1].Coords), Convert(solid[n + 1].Coords), Convert(solid[n + solidX].Coords)));
                }
            }
        }

        private (RawVertex[] Vertices, int SizeX, int SizeY) Patch(int faceIndex, int level)
        {
            var source = Field(13, 104, faceIndex, 3);
            var step = 1 << level;
            var sizeX = (Field(13, 104, faceIndex, 24) - 1) * step + 1;
            var sizeY = (Field(13, 104, faceIndex, 25) - 1) * step + 1;
            var vertices = new RawVertex[sizeX * sizeY];
            for (var y = 0; y < sizeY; y += step)
                for (var x = 0; x < sizeX; x += step)
                    vertices[y * sizeX + x] = ReadVertex(source++);
            for (var y = 0; y < sizeY; y += step)
                for (var x = 0; x < sizeX - 1; x += step * 2)
                    Subdivide(vertices, level, y * sizeX + x, step);
            for (var x = 0; x < sizeX; x++)
                for (var y = 0; y < sizeY - 1; y += step * 2)
                    Subdivide(vertices, level, y * sizeX + x, sizeX * step);
            return (vertices, sizeX, sizeY);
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
