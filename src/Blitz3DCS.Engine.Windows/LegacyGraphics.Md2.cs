using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static readonly Dictionary<int, Md2Animation> Md2Models = [];

    public static int LoadMD2(string file, int parent = 0)
    {
        Md2Animation animation;
        try
        {
            using var stream = File.OpenRead(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file));
            animation = new Md2Animation(stream);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return 0; }
        int mesh = CreateMesh(parent);
        try
        {
            animation.Build(CreateSurface(mesh), AddVertex, AddTriangle, VertexNormal);
            Md2Models.Add(mesh, animation);
            return mesh;
        }
        catch { FreeEntity(mesh); throw; }
    }

    public static void AnimateMD2(int entity, int mode = 1, float speed = 1, int first = 0, int last = 9999, float transition = 0)
    {
        var animation = Md2Models[entity];
        animation.Start(mode, speed, first, last, transition);
        animation.Write(GetSurface(entity, 1), VertexCoords, VertexNormal);
    }

    public static int MD2AnimLength(int entity) => Md2Models[entity].Length;
    public static float MD2AnimTime(int entity) => Md2Models[entity].Time;
    public static int MD2Animating(int entity) => Md2Models[entity].Playing ? 1 : 0;

    // World::update animates enabled entities only.
    private static void UpdateMd2(SceneGraph scene, float elapsed)
    {
        foreach (var (entity, animation) in Md2Models)
        {
            if (!animation.Playing || !scene.IsVisibleInHierarchy(entity)) continue;
            animation.Advance(elapsed);
            animation.Write(GetSurface(entity, 1), VertexCoords, VertexNormal);
        }
    }

    /// <summary>An MD2 model has no Object::collide of its own, so polygon picks and collisions pass through it.</summary>
    private static bool IsMd2(MeshEntity mesh) => Md2Models.Count != 0 && Md2Models.ContainsKey(mesh.Entity);
}
