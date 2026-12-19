using Blitz3DCS.Engine;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

public sealed class ThreeDsModelLoaderTests
{
    [Fact]
    public void Static_mesh_preserves_blitz3d_coordinates_winding_and_material()
    {
        using var stream = SampleModel();
        var model = ThreeDsModelLoader.Load(stream);

        var node = Assert.Single(model.Root.Children);
        Assert.Equal("Model", node.Name);
        var mesh = Assert.IsType<B3dMesh>(node.Mesh);
        Assert.Equal(new B3dVector3(1, 3, 2), mesh.Vertices[0].Position);
        Assert.All(mesh.Vertices[0].TextureCoordinates, uv => Assert.Equal(new[] { .25f, .25f }, uv));
        Assert.Equal(2, mesh.Vertices[0].TextureCoordinates.Count);
        var group = Assert.Single(mesh.TriangleGroups);
        Assert.Equal(new B3dTriangle(0, 2, 1), Assert.Single(group.Triangles));
        Assert.Equal("mask", model.Brushes[group.BrushId].Name);
        Assert.Equal("MASK.JPG", model.Textures[Assert.Single(model.Brushes[group.BrushId].TextureIds)].Name);
    }

    private static MemoryStream SampleModel()
    {
        var positions = Chunk(0x4110, writer =>
        {
            writer.Write((ushort)3);
            foreach (var coordinate in new[] { 1f, 2f, 3f, 1f, 3f, 3f, 2f, 2f, 3f })
                writer.Write(coordinate);
        });
        var mapping = Chunk(0x4140, writer =>
        {
            writer.Write((ushort)3);
            foreach (var coordinate in new[] { .25f, .75f, 0f, 0f, 1f, 1f })
                writer.Write(coordinate);
        });
        var faces = Chunk(0x4120, writer =>
        {
            foreach (var value in new ushort[] { 1, 0, 1, 2, 0 }) writer.Write(value);
            writer.Write(Chunk(0x4130, group =>
            {
                group.Write("mask\0"u8);
                group.Write((ushort)1);
                group.Write((ushort)0);
            }));
        });
        var obj = Chunk(0x4000, writer =>
        {
            writer.Write("Model\0"u8);
            writer.Write(Chunk(0x4100, mesh =>
            {
                mesh.Write(positions);
                mesh.Write(mapping);
                mesh.Write(faces);
            }));
        });
        var material = Chunk(0xafff, writer =>
        {
            writer.Write(Chunk(0xa000, name => name.Write("mask\0"u8)));
            writer.Write(Chunk(0xa200, map => map.Write(Chunk(0xa300, name => name.Write("MASK.JPG\0"u8)))));
        });
        return new MemoryStream(Chunk(0x4d4d, main =>
            main.Write(Chunk(0x3d3d, scene =>
            {
                // loader_3ds.cpp resolves face materials by name while reading, so materials come first.
                scene.Write(material);
                scene.Write(obj);
            }))));

    }

    [Fact]
    public void Identity_loader_matrix_keeps_file_coordinates_and_winding()
    {
        using var stream = SampleModel();
        var mesh = Assert.IsType<B3dMesh>(Assert.Single(ThreeDsModelLoader.Load(stream, LoaderConversion.Identity).Root.Children).Mesh);
        Assert.Equal(new B3dVector3(1, 2, 3), mesh.Vertices[0].Position);
        Assert.Equal(new B3dTriangle(0, 1, 2), Assert.Single(Assert.Single(mesh.TriangleGroups).Triangles));
    }

    [Fact]
    public void Scaling_loader_matrix_scales_vertices_without_reversing_winding()
    {
        using var stream = SampleModel();
        var conversion = new LoaderConversion(new(2, 0, 0), new(0, 2, 0), new(0, 0, 2));
        var mesh = Assert.IsType<B3dMesh>(Assert.Single(ThreeDsModelLoader.Load(stream, conversion).Root.Children).Mesh);
        Assert.Equal(new B3dVector3(2, 4, 6), mesh.Vertices[0].Position);
        Assert.Equal(new B3dTriangle(0, 1, 2), Assert.Single(Assert.Single(mesh.TriangleGroups).Triangles));
    }

    [Fact]
    public void Animated_load_applies_mesh_matrix_keyframer_hierarchy_pivot_and_tracks()
    {
        using var stream = new MemoryStream(KeyframedModel());

        var model = ThreeDsModelLoader.Load(stream, LoaderConversion.Identity, animate: true);

        Assert.Equal(50, model.Animation!.FrameCount);
        var dummy = Assert.Single(model.Root.Children);
        Assert.Equal("Pivot", dummy.Name);
        Assert.Equal(new B3dAnimationKey(1, 0, new(1, 2, 3), null, null), Assert.Single(dummy.Keys));
        var box = Assert.Single(dummy.Children);
        Assert.Equal("Box", box.Name);
        Assert.Equal(new B3dVector3(10, 20, 30), box.Position);
        // TRMATRIX moves the vertex to local space; the keyframer pivot then shifts it.
        Assert.Equal(new B3dVector3(0, 0, 0), box.Mesh!.Vertices[0].Position);
        Assert.Equal(2, box.Keys.Count);
        Assert.Equal(new B3dQuaternion(1, 0, 0, 0), box.Keys[0].Rotation);
        var half = MathF.Sqrt(.5f);
        var turned = box.Keys[1].Rotation!.Value;
        Assert.Equal(10, box.Keys[1].Frame);
        Assert.Equal(half, turned.W, 5);
        Assert.Equal(half, turned.Z, 5);
    }

    [Fact]
    public void Static_load_keeps_the_keyframer_hierarchy_without_tracks()
    {
        using var stream = new MemoryStream(KeyframedModel());

        var model = ThreeDsModelLoader.Load(stream, LoaderConversion.Identity);

        Assert.Null(model.Animation);
        var box = Assert.Single(Assert.Single(model.Root.Children).Children);
        Assert.Empty(box.Keys);
        Assert.Equal(new B3dVector3(0, 0, 0), box.Mesh!.Vertices[0].Position);
    }

    private static byte[] KeyframedModel()
    {
        var obj = Chunk(0x4000, writer =>
        {
            writer.Write("Box\0"u8);
            writer.Write(Chunk(0x4100, mesh =>
            {
                mesh.Write(Chunk(0x4110, list =>
                {
                    list.Write((ushort)3);
                    foreach (var value in new[] { 11f, 20f, 30f, 12f, 20f, 30f, 11f, 21f, 30f }) list.Write(value);
                }));
                mesh.Write(Chunk(0x4120, faces => { foreach (var value in new ushort[] { 1, 0, 1, 2, 0 }) faces.Write(value); }));
                mesh.Write(Chunk(0x4160, matrix =>
                {
                    foreach (var value in new[] { 1f, 0, 0, 0, 1, 0, 0, 0, 1, 10, 20, 30 }) matrix.Write(value);
                }));
            }));
        });
        static byte[] Track(ushort id, Action<BinaryWriter> keys, int count) => Chunk(id, track =>
        {
            track.Write((ushort)0);
            track.Write(new byte[8]);
            track.Write((ushort)count);
            track.Write((ushort)0);
            keys(track);
        });
        var dummy = Chunk(0xb002, node =>
        {
            node.Write(Chunk(0xb030, id => id.Write((ushort)0)));
            node.Write(Chunk(0xb010, header =>
            {
                header.Write("$$$DUMMY\0"u8);
                header.Write((ushort)0);
                header.Write((ushort)0);
                header.Write((ushort)65535);
            }));
            node.Write(Chunk(0xb011, name => name.Write("Pivot\0"u8)));
            node.Write(Track(0xb020, keys =>
            {
                foreach (var (time, x) in new[] { (0, 1f), (60, 9f) })
                {
                    keys.Write(time);
                    keys.Write((ushort)1); // A tension value precedes the key's data.
                    keys.Write(.5f);
                    keys.Write(x);
                    keys.Write(x + 1);
                    keys.Write(x + 2);
                }
            }, 2));
        });
        var box = Chunk(0xb002, node =>
        {
            node.Write(Chunk(0xb030, id => id.Write((ushort)1)));
            node.Write(Chunk(0xb010, header =>
            {
                header.Write("Box\0"u8);
                header.Write((ushort)0);
                header.Write((ushort)0);
                header.Write((ushort)0);
            }));
            node.Write(Chunk(0xb013, pivot => { pivot.Write(1f); pivot.Write(0f); pivot.Write(0f); }));
            node.Write(Track(0xb021, keys =>
            {
                foreach (var (time, angle, z) in new[] { (0, 0f, 0f), (10, MathF.PI / 2, 1f) })
                {
                    keys.Write(time);
                    keys.Write((ushort)0);
                    keys.Write(angle);
                    keys.Write(0f);
                    keys.Write(0f);
                    keys.Write(z);
                }
            }, 2));
        });
        var keyframer = Chunk(0xb000, writer =>
        {
            writer.Write(Chunk(0xb00a, header =>
            {
                header.Write((ushort)5);
                header.Write("scene\0"u8);
                header.Write((ushort)50);
            }));
            writer.Write(dummy);
            writer.Write(box);
        });
        return Chunk(0x4d4d, main =>
        {
            main.Write(Chunk(0x3d3d, scene => scene.Write(obj)));
            main.Write(keyframer);
        });
    }

    [Fact]
    public void Rejects_child_chunk_that_runs_past_its_parent()
    {
        using var stream = new MemoryStream([0x4d, 0x4d, 12, 0, 0, 0, 0x3d, 0x3d, 16, 0, 0, 0]);
        Assert.Throws<InvalidDataException>(() => ThreeDsModelLoader.Load(stream));
    }

    private static byte[] Chunk(ushort id, Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(id);
        writer.Write(0);
        write(writer);
        stream.Position = sizeof(ushort);
        writer.Write((int)stream.Length);
        return stream.ToArray();
    }
}
