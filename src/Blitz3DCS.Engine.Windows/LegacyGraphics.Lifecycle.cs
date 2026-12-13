namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    /// <summary>Frees selected world entities, brush handles, and world textures. Blitz2D images survive until FreeImage or display shutdown.</summary>
    public static void ClearWorld(int entities = 1, int brushes = 1, int textures = 1)
    {
        CheckThreadIfStarted();
        if (entities != 0)
        {
            var scene = RequireScene();
            foreach (var root in scene.GetRootEntityIds()) FreeEntity(root);
        }

        if (brushes != 0)
            foreach (var brush in Brushes.Keys.ToArray()) FreeBrush(brush);

        if (textures != 0)
        {
            // Blitz2D images share the texture registry, but their storage belongs to the image.
            var imageTextures = Images.Values.Select(image => image.Texture).ToHashSet();
            foreach (var texture in Textures.Keys.ToArray())
                if (!imageTextures.Contains(texture)) FreeTexture(texture);
        }
    }
}
