using System.Numerics;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

public sealed class RenderingParityTests
{
    [Fact]
    public void ArbitraryImageTransformsPreserveHandlesAndPixels()
    {
        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255];
        var rotate = new ImageTransform(2, 1, 1, 0, 0, 1, -1, 0);
        Assert.Equal((1, 2, 1, 1), (rotate.Width, rotate.Height, rotate.HandleX, rotate.HandleY));
        Assert.Equal(pixels, rotate.Apply(pixels, false, 0, 0, 0, 0));
        var mirror = new ImageTransform(2, 1, 0, 0, -1, 0, 0, 1);
        Assert.Equal(new byte[] { 0, 255, 0, 255, 255, 0, 0, 255 }, mirror.Apply(pixels, true, 0, 0, 0, 0));
        var shrink = new ImageTransform(2, 1, 0, 0, .5f, 0, 0, 1);
        Assert.Equal(new byte[] { 128, 128, 0, 255 }, shrink.Apply(pixels, true, 0, 0, 0, 0));
        Assert.Throws<ArgumentException>(() => new ImageTransform(2, 1, 0, 0, 0, 1, 0, 0));
    }

    [Fact]
    public void OverlappingBoundsAloneDoNotImplyTriangleContact()
    {
        var world = new SceneTransform(new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default);
        var a = new MeshIntersection(world);
        var b = new MeshIntersection(world);
        a.Add(Vector3.Zero, Vector3.UnitX, Vector3.UnitY);
        b.Add(new(1, 1, 0), new(1, .25f, 0), new(.25f, 1, 0));
        Assert.False(a.Intersects(b));
        b.Add(new(.1f, .1f, -1), new(.1f, .1f, 1), new(2, 2, 0));
        Assert.True(a.Intersects(b));
    }

    [Fact]
    public void LineEditorSupportsInsertionDeletionAndCp1252()
    {
        var cursor = new TextCursor();
        cursor.Locate(2, 4, 100, 100);
        var keys = new Queue<int>([65, 66, 31, 128, 30, 8, 13]);
        Assert.Equal("A€", cursor.ReadLine(keys.Dequeue, (_, _) => { }, 12));
        Assert.Equal((0, 16), (cursor.X, cursor.Y));
    }
}
