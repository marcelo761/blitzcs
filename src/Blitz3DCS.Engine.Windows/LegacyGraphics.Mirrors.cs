using System.Numerics;
using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// Mirrors (world.cpp:580-606): before each camera draws the world, it draws it once per visible mirror,
/// reflected through the mirror's local XZ plane with reversed triangle winding. Nothing clips the reflection;
/// as in Blitz3D, the normal pass then draws over it, usually with a translucent floor at the mirror.
/// </summary>
public static partial class LegacyGraphics
{
    private static readonly List<int> MirrorEntities = [];
    private static readonly List<int> VisibleMirrorScratch = [];

    public static int CreateMirror(int parent = 0)
    {
        CheckThreadIfStarted();
        var id = RequireScene().CreatePivot(parent);
        MirrorEntities.Add(id);
        return id;
    }

    private static void ForgetMirror(int entity) => MirrorEntities.Remove(entity);

    private static List<int> VisibleMirrors(SceneGraph scene)
    {
        VisibleMirrorScratch.Clear();
        foreach (var mirror in MirrorEntities)
            if (scene.IsVisibleInHierarchy(mirror)) VisibleMirrorScratch.Add(mirror);
        return VisibleMirrorScratch;
    }

    /// <summary>The camera reflected through a mirror: t * scale(1,-1,1) * -t * camera, in row-vector order.</summary>
    internal static Matrix4x4 MirrorCameraWorld(Matrix4x4 cameraWorld, Matrix4x4 mirrorWorld)
    {
        if (!Matrix4x4.Invert(mirrorWorld, out var inverse))
            throw new InvalidOperationException("The mirror transform is not invertible.");
        return cameraWorld * inverse * Matrix4x4.CreateScale(1, -1, 1) * mirrorWorld;
    }

    private static void DrawMirrorPasses(D3D11Renderer renderer, SceneGraph scene, CameraState camera,
        Matrix4x4 cameraWorld, Matrix4x4 projection, D3D11Texture? target, List<int> mirrors,
        Vector3 ambient, ReadOnlySpan<D3D11Light> lights)
    {
        if (mirrors.Count == 0) return;
        renderer.FlippedWinding = true;
        try
        {
            foreach (var mirror in mirrors)
            {
                var reflected = MirrorCameraWorld(cameraWorld, ToWorldMatrix(scene.GetRenderTransform(mirror)));
                Matrix4x4.Invert(reflected, out var view);
                renderer.SetSceneLighting(ambient, new Vector3(reflected.M41, reflected.M42, reflected.M43), lights);
                DrawSceneMeshes(renderer, scene, camera, reflected, view, projection, target);
            }
        }
        finally { renderer.FlippedWinding = false; }
    }
}
