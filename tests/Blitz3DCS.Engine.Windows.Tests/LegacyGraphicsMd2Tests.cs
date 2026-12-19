using Blitz3DCS.Engine;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

/// <summary>MD2 commands against bbblitz3d.cpp and md2model.cpp.</summary>
public sealed class LegacyGraphicsMd2Tests
{
    // A 16x16 quad in x/z (two triangles) whose frame f is raised by f units.
    private static string WriteModel(string directory, int frameCount)
    {
        var path = Path.Combine(directory, "quad.md2");
        using var writer = new BinaryWriter(File.Create(path));
        const int stride = 40 + 16;
        const int frames = 68 + 16 + 24;
        foreach (var n in new[] { 0x32504449, 8, 16, 16, stride, 0, 4, 4, 2, 0, frameCount, 68, 68, 84, frames, 0, frames + stride * frameCount })
            writer.Write(n);
        foreach (short n in new short[] { 0, 0, 16, 0, 16, 16, 0, 16 }) writer.Write(n);
        foreach (short n in new short[] { 0, 2, 1, 0, 2, 1, 0, 3, 2, 0, 3, 2 }) writer.Write(n);
        for (var f = 0; f < frameCount; f++)
        {
            // MD2 axes (x, y, z) become (y, z, x): bytes (z, x, y-up).
            foreach (float n in new[] { 1f, 1, 1, 0, 0, f }) writer.Write(n);
            writer.Write(new byte[16]);
            writer.Write(new byte[] { 0, 0, 0, 5, 0, 16, 0, 5, 16, 16, 0, 5, 16, 0, 0, 5 });
        }
        return path;
    }

    [Fact]
    public void Polygon_picks_pass_through_md2_models_hidden_ones_do_not_animate_and_copies_start_at_frame_zero()
    {
        var directory = Directory.CreateTempSubdirectory("blitzcs-md2-");
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            var model = LegacyGraphics.LoadMD2(WriteModel(directory.FullName, 3));
            Assert.NotEqual(0, model);
            Assert.Equal("MD2", LegacyGraphics.EntityClass(model));
            var surface = LegacyGraphics.GetSurface(model, 1);
            Assert.Equal(1f, LegacyGraphics.VertexNY(surface, 0), 5);

            // Object::collide is not overridden by MD2Model: polygon picks miss, sphere picks still hit.
            LegacyScene.EntityPickMode(model, 2);
            Assert.Equal(0, LegacyGraphics.LinePick(8, 10, 8, 0, -20, 0));
            Assert.Equal(0, LegacyGraphics.LinePick(8, -10, 8, 0, 20, 0));
            LegacyScene.EntityPickMode(model, 1);
            LegacyScene.EntityRadius(model, 4);
            Assert.Equal(model, LegacyGraphics.LinePick(0, 10, 0, 0, -20, 0));

            LegacyGraphics.AnimateMD2(model, 1, 1, 0, 2);
            LegacyGraphics.UpdateWorld(.5f);
            Assert.Equal(.5f, LegacyGraphics.MD2AnimTime(model));
            Assert.Equal(.5f, LegacyGraphics.VertexY(surface, 0), 5);
            LegacyScene.HideEntity(model);
            LegacyGraphics.UpdateWorld(.25f);
            Assert.Equal(.5f, LegacyGraphics.MD2AnimTime(model));
            LegacyScene.ShowEntity(model);

            var copy = LegacyGraphics.CopyEntity(model);
            Assert.Equal(0, LegacyGraphics.MD2Animating(copy));
            Assert.Equal(0f, LegacyGraphics.MD2AnimTime(copy));
            Assert.Equal(0f, LegacyGraphics.VertexY(LegacyGraphics.GetSurface(copy, 1), 0));
            Assert.Equal(1, LegacyGraphics.MD2Animating(model));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
            directory.Delete(true);
        }
    }
}
