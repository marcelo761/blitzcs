using Blitz3DCS.Engine;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

public sealed class ModelConversionTests
{
    [Fact]
    public void Columns_are_the_images_of_the_file_axes()
    {
        Assert.Equal(new B3dVector3(1, 3, 2), LoaderConversion.SwapYZ.Transform(new(1, 2, 3)));
        var c = new LoaderConversion(new(0, 0, 1), new(1, 0, 0), new(0, 1, 0));
        Assert.Equal(new B3dVector3(2, 3, 1), c.Transform(new(1, 2, 3)));
        Assert.True(LoaderConversion.SwapYZ.FlipsWinding);
        Assert.False(c.FlipsWinding);
    }

    [Fact]
    public void Mirrored_conversion_maps_nodes_normals_keys_and_reverses_winding()
    {
        var mirrorZ = new LoaderConversion(new(1, 0, 0), new(0, 1, 0), new(0, 0, -1));
        var half = MathF.Sqrt(.5f);
        var child = new B3dNode
        {
            Name = "child",
            Position = new(1, 2, 3),
            Scale = new(1, 2, 3),
            // 90 degrees about +X.
            Rotation = new(half, half, 0, 0),
            Mesh = new B3dMesh()
        };
        child.Mesh.Vertices.Add(new(new(1, 2, 3), new(0, 0, 1), null, []));
        var group = new B3dTriangleGroup(-1);
        group.Triangles.Add(new(0, 1, 2));
        child.Mesh.TriangleGroups.Add(group);
        child.Keys.Add(new B3dAnimationKey(7, 1, new(4, 5, 6), new(2, 2, 2), new(half, 0, half, 0)));
        var root = new B3dNode { Scale = new(1, 1, 1), Rotation = new(1, 0, 0, 0) };
        root.Children.Add(child);
        var model = new B3dModel(0, root, [], [], null, null);

        ModelConversion.Apply(model, mirrorZ);

        Assert.Equal(new B3dVector3(1, 2, -3), child.Position);
        Assert.Equal(new B3dVector3(1, 2, 3), child.Scale);
        // Mirroring keeps the transformed axis and negates the angle (loader_x.cpp:38-42).
        Assert.Equal(half, child.Rotation.W, 5);
        Assert.Equal(-half, child.Rotation.X, 5);
        Assert.Equal(new B3dVector3(1, 2, -3), child.Mesh.Vertices[0].Position);
        // Normals use Blitz3D Matrix::cofactor (geom.h:304), which keeps (0,0,1) under a Z mirror.
        Assert.Equal(new B3dVector3(0, 0, 1), child.Mesh.Vertices[0].Normal);
        Assert.Equal(new B3dTriangle(0, 2, 1), Assert.Single(group.Triangles));
        var key = Assert.Single(child.Keys);
        Assert.Equal(new B3dVector3(4, 5, -6), key.Position);
        Assert.Equal(new B3dVector3(2, 2, 2), key.Scale);
        Assert.Equal(half, key.Rotation!.Value.W, 5);
        Assert.Equal(-half, key.Rotation!.Value.Y, 5);
        Assert.Equal(new B3dQuaternion(1, 0, 0, 0), root.Rotation);
    }

    [Fact]
    public void Identity_conversion_leaves_the_model_untouched()
    {
        var node = new B3dNode { Position = new(1, 2, 3), Scale = new(1, 1, 1), Rotation = new(.5f, .5f, .5f, .5f) };
        var model = new B3dModel(0, node, [], [], null, null);
        Assert.Same(model, ModelConversion.Apply(model, LoaderConversion.Identity));
        Assert.Equal(new B3dQuaternion(.5f, .5f, .5f, .5f), node.Rotation);
    }
}
