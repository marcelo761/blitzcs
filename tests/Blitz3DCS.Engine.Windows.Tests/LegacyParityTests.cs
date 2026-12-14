using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

public sealed class LegacyParityTests
{
    [Fact]
    public void ClassesAndMatrixUseWorldSpace()
    {
        var previous = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            var pivot = LegacyScene.CreatePivot();
            var mesh = LegacyGraphics.CreateMesh(pivot);
            LegacyScene.PositionEntity(pivot, 7, 8, 9);
            LegacyScene.ScaleEntity(pivot, 2, 3, 4);
            LegacyScene.PositionEntity(mesh, 2, 0, 0);
            Assert.Equal(11, LegacyScene.GetMatElement(mesh, 3, 0));
            Assert.Equal(3, LegacyScene.GetMatElement(mesh, 1, 1));
            Assert.Equal("Pivot", LegacyGraphics.EntityClass(pivot));
            Assert.Equal("Mesh", LegacyGraphics.EntityClass(mesh));
            Assert.Equal("Camera", LegacyGraphics.EntityClass(LegacyGraphics.CreateCamera()));
            Assert.Equal("Light", LegacyGraphics.EntityClass(LegacyGraphics.CreateLight()));
            Assert.Equal("Plane", LegacyGraphics.EntityClass(LegacyGraphics.CreatePlane()));
            Assert.Equal("Sprite", LegacyGraphics.EntityClass(LegacyGraphics.CreateSprite()));
            var surface = LegacyGraphics.CreateSurface(mesh);
            var v = LegacyGraphics.AddVertex(surface, 0, 0, 0);
            LegacyGraphics.VertexNormal(surface, v, 0, 0, 2);
            LegacyGraphics.VertexColor(surface, v, 5, 0, 0, .5f);
            float originalAlpha = LegacyGraphics.VertexAlpha(surface, v);
            LegacyGraphics.LightMesh(mesh, 100, 0, 0, 1, 0, 0, 2);
            LegacyGraphics.LightMesh(mesh, 0, 100, 0, 1, 0, 0, -2);
            Assert.Equal(55f, LegacyGraphics.VertexRed(surface, v), 3);
            Assert.Equal(0f, LegacyGraphics.VertexGreen(surface, v));
            Assert.Equal(originalAlpha, LegacyGraphics.VertexAlpha(surface, v));
        }
        finally { LegacyGraphics.ResetForTests(); LegacyScene.Current = previous; }
    }

    [Fact]
    public void TextureRulesAccumulateAndReset()
    {
        var rules = new TextureFilters();
        rules.Add(".png", 2);
        rules.Add("mask", 4);
        Assert.Equal(15, rules.Apply("Mask.PNG", 0));
        rules.Clear();
        Assert.Equal(16, rules.Apply("mask.png", 16));
        rules.Reset();
        Assert.Equal(9, rules.Apply("mask.png", 0));
    }
}
