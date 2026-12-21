using Blitz3DCS.Engine;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

/// <summary>Terrain commands against bbblitz3d.cpp and terrainrep.cpp.</summary>
public sealed class LegacyGraphicsTerrainTests
{
    [Fact]
    public void Picks_hit_the_full_resolution_height_field_whatever_the_detail_level()
    {
        WithCleanState(() =>
        {
            var terrain = LegacyGraphics.CreateTerrain(16);
            LegacyGraphics.TerrainDetail(terrain, 0);
            LegacyGraphics.ModifyTerrain(terrain, 5, 7, 1, 1);
            LegacyScene.ScaleEntity(terrain, 1, 10, 1);
            LegacyScene.EntityPickMode(terrain, 2);

            // Cell edges are triangle edges at full resolution, so the height is linear along them.
            Assert.Equal(terrain, LegacyGraphics.LinePick(5.25f, 50, 7, 0, -100, 0));
            Assert.Equal(7.5f, LegacyScene.PickedY(), 4);
            Assert.Equal(TerrainGrid.CollisionTriangleIndex, LegacyScene.PickedTriangle());
            Assert.Equal(terrain, LegacyGraphics.LinePick(5, 50, 6.5f, 0, -100, 0));
            Assert.Equal(5, LegacyScene.PickedY(), 4);
            Assert.Equal(terrain, LegacyGraphics.LinePick(12, 50, 12, 0, -100, 0));
            Assert.Equal(0, LegacyScene.PickedY(), 4);

            // A non-realtime change reaches the collision triangles too (.5 is stored as byte 127).
            LegacyGraphics.ModifyTerrain(terrain, 5, 7, .5f);
            Assert.Equal(terrain, LegacyGraphics.LinePick(5.25f, 50, 7, 0, -100, 0));
            Assert.Equal(7.5f * 127 / 255, LegacyScene.PickedY(), 4);
        });
    }

    [Fact]
    public void Height_samples_and_projection_use_the_byte_height_and_world_transform()
    {
        WithCleanState(() =>
        {
            var terrain = LegacyGraphics.CreateTerrain(4);
            LegacyScene.PositionEntity(terrain, 10, 20, 30);
            LegacyScene.ScaleEntity(terrain, 2, 3, 4);
            LegacyGraphics.ModifyTerrain(terrain, 1, 1, 0.5f);

            var height = 127f / 255;
            Assert.Equal(height, LegacyGraphics.TerrainHeight(terrain, 1, 1));
            Assert.Equal(0, LegacyGraphics.TerrainHeight(terrain, 2, 1));
            Assert.Equal(12, LegacyGraphics.TerrainX(terrain, 12, 99, 34));
            Assert.Equal(20 + 3 * height, LegacyGraphics.TerrainY(terrain, 12, 99, 34), 4);
            Assert.Equal(34, LegacyGraphics.TerrainZ(terrain, 12, 99, 34));
        });
    }

    [Fact]
    public void Terrain_sizes_and_heightmaps_fail_like_the_original()
    {
        WithCleanState(() =>
        {
            Assert.Equal("Illegal terrain size", Assert.Throws<ArgumentException>(() => LegacyGraphics.CreateTerrain(12)).Message);
            Assert.Equal("Illegal terrain size", Assert.Throws<ArgumentException>(() => LegacyGraphics.CreateTerrain(0)).Message);
            Assert.Equal("Unable to load heightmap image",
                Assert.Throws<InvalidOperationException>(() => LegacyGraphics.LoadTerrain("missing-heightmap.bmp")).Message);
            var terrain = LegacyGraphics.CreateTerrain(1);
            Assert.Equal(1, LegacyGraphics.TerrainSize(terrain));
            Assert.Equal("Terrain", LegacyGraphics.EntityClass(terrain));
        });
    }

    private static void WithCleanState(Action action)
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            action();
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }
}
