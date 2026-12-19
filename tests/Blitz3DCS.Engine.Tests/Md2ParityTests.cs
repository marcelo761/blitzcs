using System.Numerics;
using Xunit;

namespace Blitz3DCS.Engine.Tests;

/// <summary>Md2Animation against md2rep.cpp and md2model.cpp.</summary>
public sealed class Md2ParityTests
{
    // One triangle, three vertices; frame f translates every vertex by (0, 4f, 0) in MD2 axes (= x after the
    // swizzle) and stores normal index 5 + f.
    private static Md2Animation Model(int frameCount)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        const int stride = 40 + 12;
        int frames = 68 + 12 + 12;
        foreach (var n in new[] { 0x32504449, 8, 16, 16, stride, 0, 3, 3, 1, 0, frameCount, 68, 68, 80, frames, 0, frames + stride * frameCount })
            writer.Write(n);
        foreach (short n in new short[] { 0, 0, 16, 0, 0, 16 }) writer.Write(n);
        foreach (short n in new short[] { 0, 1, 2, 0, 1, 2 }) writer.Write(n);
        for (var f = 0; f < frameCount; f++)
        {
            foreach (float n in new[] { 1f, 1, 1, 0, 4f * f, 0 }) writer.Write(n);
            writer.Write(new byte[16]);
            var normal = (byte)(5 + f);
            writer.Write(new byte[] { 0, 0, 0, normal, 0, 1, 0, normal, 0, 0, 1, normal });
        }
        stream.Position = 0;
        return new Md2Animation(stream);
    }

    private static (Vector3 Position, Vector3 Normal) Vertex0(Md2Animation model)
    {
        Vector3 p = default, n = default;
        model.Write(1, (_, i, x, y, z) => { if (i == 0) p = new(x, y, z); }, (_, i, x, y, z) => { if (i == 0) n = new(x, y, z); });
        return (p, n);
    }

    [Fact]
    public void Vertex_normals_come_from_the_quake_table_swizzled_to_y_z_x()
    {
        var model = Model(2);
        var normals = new Dictionary<int, Vector3>();
        model.Build(1, (_, _, _, _, _, _, _) => normals.Count, (_, _, _, _) => 0, (_, i, x, y, z) => normals[i] = new(x, y, z));
        // md2norms[5] is (0, 0, 1): up once swizzled.
        Assert.Equal(new Vector3(0, 1, 0), normals[0]);
        model.Start(3, 1, 0, 1, 0);
        model.Advance(.5f);
        // Halfway to md2norms[6] (0, .850651, .525731), unnormalized like the original.
        Assert.Equal((new Vector3(.850651f, .525731f, 0) - Vector3.UnitY) * .5f + Vector3.UnitY, Vertex0(model).Normal);
    }

    [Fact]
    public void A_transition_takes_one_step_per_update_whatever_the_elapsed_time()
    {
        var model = Model(3);
        model.Start(1, 1, 2, 2, 0); // a single frame: shown at once
        Assert.Equal(new Vector3(8, 0, 0), Vertex0(model).Position);
        model.Start(1, 1, 0, 2, 4);
        Assert.True(model.Playing);
        Assert.Equal(new Vector3(8, 0, 0), Vertex0(model).Position);
        model.Advance(0);
        Assert.Equal(new Vector3(6, 0, 0), Vertex0(model).Position);
        model.Advance(100);
        model.Advance(0);
        Assert.Equal(new Vector3(2, 0, 0), Vertex0(model).Position);
        Assert.Equal(0, model.Time);
        // The fourth step ends the transition and the same update advances the clip.
        model.Advance(.5f);
        Assert.Equal(.5f, model.Time);
        Assert.Equal(new Vector3(2, 0, 0), Vertex0(model).Position);
    }

    [Fact]
    public void Loops_and_ping_pongs_wrap_once_per_update()
    {
        var model = Model(3);
        model.Start(1, 10, 0, 2, 0);
        model.Advance(1);
        Assert.Equal(8, model.Time);
        model.Start(2, 5, 0, 2, 0);
        model.Advance(1);
        Assert.Equal(-1, model.Time);
        model.Advance(1);
        Assert.Equal(6, model.Time); // -1 - 5 = -6 < 0: mirrored once about the first frame
    }

    [Fact]
    public void A_loop_blends_its_second_last_frame_back_to_the_first()
    {
        var model = Model(3);
        model.Start(1, 1, 0, 2, 0);
        model.Advance(1.5f);
        Assert.Equal(1.5f, model.Time);
        // render_b would be the last frame: a loop goes back to the first instead.
        Assert.Equal(new Vector3(2, 0, 0), Vertex0(model).Position);
    }

    [Fact]
    public void Arguments_are_swapped_and_clamped_and_any_mode_or_speed_is_accepted()
    {
        var model = Model(3);
        model.Start(3, -1, 9999, -5, 0);
        Assert.Equal(2, model.Time); // negative speed starts at the last frame
        model.Advance(1);
        Assert.Equal(1, model.Time);
        model.Start(7, float.NaN, 0, 2, float.NaN);
        Assert.True(model.Playing);
        model.Advance(1);
        // NaN fails both bound checks, so the clip neither wraps nor ends.
        Assert.True(model.Playing);
        Assert.True(float.IsNaN(model.Time));
        _ = Vertex0(model);
        model.Start(5, 1, 0, 2, 0);
        model.Advance(9);
        Assert.False(model.Playing); // an unknown mode ends like a one-shot
        Assert.Equal(2, model.Time);
        model.Start(0, 1, 0, 2, 0);
        Assert.False(model.Playing);
    }

    [Fact]
    public void A_copy_starts_stopped_at_frame_zero()
    {
        var model = Model(3);
        model.Start(1, 1, 0, 2, 0);
        model.Advance(1.25f);
        var copy = model.Copy();
        Assert.True(model.Playing);
        Assert.False(copy.Playing);
        Assert.Equal(0, copy.Time);
        Assert.Equal(Vector3.Zero, Vertex0(copy).Position);
    }
}
