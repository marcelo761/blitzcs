using Blitz3DCS.Engine;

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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return 0; }
        if (image.Width != image.Height) throw new ArgumentException("Terrain must be square.");
        return AddTerrain(new TerrainGrid(image.Width, image.Rgba8), parent);
    }

    private static readonly Dictionary<int, TerrainGrid> Terrains = [];

    public static int CreateTerrain(int size, int parent = 0) => AddTerrain(new TerrainGrid(size), parent);

    private static int AddTerrain(TerrainGrid grid, int parent)
    {
        int entity = CreateMesh(parent);
        try
        {
            int surface = CreateSurface(entity);
            grid.Build(surface, AddVertex, AddTriangle, VertexNormal);
            RecordTerrainStats(surface);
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

    public static void ModifyTerrain(int terrain, int x, int z, float height, int realtime = 0) =>
        Terrains[terrain].Modify(GetSurface(terrain, 1), x, z, height, VertexCoords, VertexNormal);

    public static void TerrainDetail(int terrain, int detail, int morph = 0)
    {
        Terrains[terrain].SetDetail(detail, morph != 0);
        RebuildTerrain(terrain);
    }

    public static void TerrainShading(int terrain, int enable)
    {
        Terrains[terrain].SetShading(enable != 0);
        RebuildTerrain(terrain);
    }

    private static void RebuildTerrain(int terrain)
    {
        int surface = GetSurface(terrain, 1);
        ClearSurface(surface);
        Terrains[terrain].Build(surface, AddVertex, AddTriangle, VertexNormal);
        RecordTerrainStats(surface);
    }
}
