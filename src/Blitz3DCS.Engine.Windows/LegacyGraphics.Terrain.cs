using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    public static int LoadTerrain(string file, int parent = 0)
    {
        DecodedImage image;
        try
        {
            using var input = File.OpenRead(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file));
            image = DecodeImage(input);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new InvalidOperationException("Unable to load heightmap image", e);
        }
        if (image.Width != image.Height) throw new ArgumentException("Terrain must be square");
        RequireTerrainSize(image.Width);
        return AddTerrain(new TerrainGrid(image.Width, image.Rgba8), parent);
    }

    private static readonly Dictionary<int, TerrainGrid> Terrains = [];
    private static readonly Dictionary<int, TerrainView> TerrainViews = [];

    public static int CreateTerrain(int size, int parent = 0)
    {
        RequireTerrainSize(size);
        return AddTerrain(new TerrainGrid(size), parent);
    }

    private static void RequireTerrainSize(int size)
    {
        if (size < 1 || !BitOperations.IsPow2(size)) throw new ArgumentException("Illegal terrain size");
    }

    // The entity keeps one empty surface that carries its brush; the geometry is rebuilt by every render.
    private static int AddTerrain(TerrainGrid grid, int parent)
    {
        int entity = CreateMesh(parent);
        try
        {
            CreateSurface(entity);
            MeshEntities[entity].Geometry.Terrain = grid;
            Terrains.Add(entity, grid);
            return entity;
        }
        catch { FreeEntity(entity); throw; }
    }

    public static int TerrainSize(int terrain) => Terrains[terrain].Size;
    public static float TerrainHeight(int terrain, int x, int z) => Terrains[terrain].Height(x, z);
    private static SceneVector3 TerrainPoint(int terrain, float x, float y, float z) =>
        Terrains[terrain].Project(LegacyScene.Current.GetWorldTransform(terrain), x, y, z);
    public static float TerrainX(int terrain, float x, float y, float z) => TerrainPoint(terrain, x, y, z).X;
    public static float TerrainY(int terrain, float x, float y, float z) => TerrainPoint(terrain, x, y, z).Y;
    public static float TerrainZ(int terrain, float x, float y, float z) => TerrainPoint(terrain, x, y, z).Z;

    public static void ModifyTerrain(int terrain, int x, int z, float height, int realtime = 0)
    {
        Terrains[terrain].SetHeight(x, z, height, realtime != 0);
        // Collision triangles come from the height field: a new surface version re-prepares them when needed.
        Surfaces[GetSurface(terrain, 1)].Dirty = true;
    }

    public static void TerrainDetail(int terrain, int detail, int morph = 0) => Terrains[terrain].SetDetail(detail, morph != 0);

    public static void TerrainShading(int terrain, int enable) => Terrains[terrain].SetShading(enable != 0);

    private sealed class TerrainView
    {
        public readonly List<TerrainVertex> Vertices = [];
        public readonly List<uint> Indices = [];
        public D3D11Vertex[] Upload = [];
        public D3D11Mesh? Mesh;
        public bool Uploaded;
        public int Size;
    }

    /// <summary>
    /// Terrain::render for one camera: refines the terrain against the camera's frustum and eye, both taken into
    /// terrain space. Returns null when nothing of it is visible.
    /// </summary>
    private static TerrainView? RefineTerrain(int entity, TerrainGrid grid, Matrix4x4 world, Matrix4x4 cameraWorld, Matrix4x4 worldViewProjection)
    {
        if (!TerrainViews.TryGetValue(entity, out var view)) TerrainViews.Add(entity, view = new TerrainView());
        Span<Plane> planes = stackalloc Plane[6];
        LocalFrustum(worldViewProjection, planes);
        Matrix4x4.Invert(world, out var inverse);
        var eye = Vector3.Transform(new Vector3(cameraWorld.M41, cameraWorld.M42, cameraWorld.M43), inverse);
        grid.Render(planes, eye, view.Vertices, view.Indices);
        view.Uploaded = false;
        view.Size = grid.Size;
        if (view.Vertices.Count == 0) return null;
        RecordTerrainStats(view.Vertices.Count, view.Indices.Count / 3);
        return view.Indices.Count == 0 ? null : view;
    }

    /// <summary>The six clip planes of a row-vector world-view-projection with D3D depth (0..w), inside non-negative.</summary>
    private static void LocalFrustum(Matrix4x4 m, Span<Plane> planes)
    {
        var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var z = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
        planes[0] = new Plane(w + x);
        planes[1] = new Plane(w - x);
        planes[2] = new Plane(w + y);
        planes[3] = new Plane(w - y);
        planes[4] = new Plane(z);
        planes[5] = new Plane(w - z);
    }

    private static D3D11Mesh TerrainGpuMesh(D3D11Renderer renderer, TerrainView view)
    {
        if (view.Mesh is not null && view.Uploaded) return view.Mesh;
        var count = view.Vertices.Count;
        if (view.Upload.Length < count) view.Upload = new D3D11Vertex[count + 32];
        for (var index = 0; index < count; index++)
        {
            var vertex = view.Vertices[index];
            var uv = new Vector2(vertex.Position.X, view.Size - vertex.Position.Z);
            view.Upload[index] = new D3D11Vertex(vertex.Position, Vector4.One, vertex.Normal, uv, uv);
        }
        var vertices = view.Upload.AsSpan(0, count);
        var indices = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(view.Indices);
        if (view.Mesh is null || !renderer.TryUpdateResizableMesh(view.Mesh, vertices, indices))
        {
            view.Mesh?.Dispose();
            view.Mesh = renderer.CreateResizableMesh(vertices, indices, count + 32, (uint)indices.Length + 96);
        }
        view.Uploaded = true;
        return view.Mesh;
    }

    private static void CloseTerrainGpuMeshes()
    {
        foreach (var view in TerrainViews.Values) { view.Mesh?.Dispose(); view.Mesh = null; }
    }

    private static void ForgetTerrain(int entity)
    {
        Terrains.Remove(entity);
        if (TerrainViews.Remove(entity, out var view)) view.Mesh?.Dispose();
    }
}
