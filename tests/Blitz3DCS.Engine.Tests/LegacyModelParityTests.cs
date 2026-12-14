using System.Numerics;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

public sealed class LegacyModelParityTests
{
    [Fact]
    public void TerrainMirrorsImageRowsAndWrapsEdges()
    {
        var terrain = new TerrainGrid(2, [10, 40, 20, 255, 0, 0, 0, 255, 0, 0, 255, 255, 0, 0, 0, 255]);
        Assert.Equal(1f, terrain.Height(2, 2));
        Assert.Equal(40 / 255f, terrain.Height(0, 1));
        Assert.Equal(0, terrain.Height(-1, 1));
        var copy = terrain.Copy();
        copy.Modify(1, 2, 0, 0, (_, _, _, _, _) => { }, (_, _, _, _, _) => { });
        Assert.Equal(0, copy.Height(0, 0));
        Assert.Equal(1, terrain.Height(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TerrainGrid(3));
    }

    [Fact]
    public void Md2ValidatesIndicesAndSupportsIndependentInterpolation()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var n in new[] { 0x32504449, 8, 16, 16, 52, 0, 3, 3, 1, 0, 2, 68, 68, 80, 92, 196, 196 })
            writer.Write(n);
        foreach (short n in new short[] { 0, 0, 16, 0, 0, 16, 0, 1, 2, 0, 1, 2 }) writer.Write(n);
        foreach (float delta in new[] { 0f, 4f })
        {
            foreach (float n in new[] { 1f, 1, 1, 0, delta, 0 }) writer.Write(n);
            writer.Write(new byte[16]);
            writer.Write(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 });
        }
        stream.Position = 0;
        var player = new Md2Animation(stream);
        var clone = player.Copy();
        Assert.Equal(2, player.Length);
        player.Start(3, .5f, 0, 9999, 0);
        player.Advance(1);
        Assert.Equal(.5f, player.Time);
        Assert.Equal(0f, clone.Time);
        Vector3 first = default;
        player.Write(1, (_, i, x, y, z) => { if (i == 0) first = new(x, y, z); });
        Assert.Equal(new Vector3(2, 0, 0), first);
        player.Advance(1);
        Assert.False(player.Playing);
        player.Start(2, 1, 0, 1, 0);
        player.Advance(1.25f);
        Assert.Equal(.75f, player.Time);
        stream.Position = 80;
        writer.Write((short)3);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => new Md2Animation(stream));
    }
}
