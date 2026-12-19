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
                scene.Write(obj);
                scene.Write(material);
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
