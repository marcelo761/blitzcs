using System.Numerics;
using Blitz3DCS.Graphics.D3D11;
using Xunit;

namespace Blitz3DCS.Graphics.Vulkan.Tests;

[Collection("VulkanGpu")]
public sealed class VulkanContractTests
{
    [VulkanGpuFact]
    public void QueryVideoMemory_reports_positive_local_heap_on_windows()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            var mem = r.QueryVideoMemory();
            Assert.True(mem.Total > 0, $"Expected positive VRAM total, got {mem.Total}.");
            Assert.InRange(mem.Available, 0UL, mem.Total);
            Assert.False(r.IsDeviceLost);
        });
    }

    [VulkanGpuFact]
    public void TextureLodBias_validates_range_and_finiteness()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            r.TextureLodBias = -16f;
            Assert.Equal(-16f, r.TextureLodBias);
            r.TextureLodBias = 15.99f;
            Assert.Equal(15.99f, r.TextureLodBias);
            r.TextureLodBias = 0f;

            Assert.Throws<ArgumentOutOfRangeException>(() => r.TextureLodBias = float.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.TextureLodBias = float.PositiveInfinity);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.TextureLodBias = float.NegativeInfinity);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.TextureLodBias = -16.01f);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.TextureLodBias = 16f);
        });
    }

    [VulkanGpuFact]
    public void SetSceneLighting_validates_ambient_eye_count_and_type()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(new(-0.1f, 0, 0), Vector3.Zero, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(new(1.1f, 0, 0), Vector3.Zero, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(new(float.NaN, 0, 0), Vector3.Zero, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(Vector3.Zero, new(float.PositiveInfinity, 0, 0), []));

            var nine = new D3D11Light[9];
            for (var i = 0; i < 9; i++) nine[i] = new(1, Vector3.Zero, -Vector3.UnitZ, Vector3.One, 10, 1, 0, 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(Vector3.Zero, Vector3.Zero, nine));

            D3D11Light[] badType = [new(0, Vector3.Zero, -Vector3.UnitZ, Vector3.One, 10, 1, 0, 0)];
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(Vector3.Zero, Vector3.Zero, badType));
            badType[0] = new(4, Vector3.Zero, -Vector3.UnitZ, Vector3.One, 10, 1, 0, 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => r.SetSceneLighting(Vector3.Zero, Vector3.Zero, badType));

            D3D11Light[] eight = nine[..8];
            r.SetSceneLighting(new(0.1f, 0.2f, 0.3f), new(0, 1, -2), eight);
        });
    }

    [VulkanGpuFact]
    public void DrawMesh_validates_state_fog_layers_and_index_count()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
            using var tex = r.CreateTexture(2, 2, new byte[16]);
            var id = Matrix4x4.Identity;

            Assert.Throws<ArgumentNullException>(() => r.DrawMesh(null!, id, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], indexCount: 99));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, new D3D11TextureLayer[9]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], lightingDrawState: new(0x10000, 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], lightingDrawState: new(1, 0, Blend: 4)));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], lightingDrawState: new(1, 0, DepthMode: 3)));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], materialColor: new(1.2f, 0, 0, 1)));
            Assert.Throws<ArgumentException>(() => r.DrawMesh(mesh, id, [], fog: new(Vector3.Zero, 1, 10)));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [], fog: new(new(-1, 0, 0), 1, 10), worldView: id));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [new(tex, CoordinateSet: 2)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [new(tex, Blend: 7)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawMesh(mesh, id, [new(tex, BumpMatrix: new(float.NaN, 0, 0, 0))]));

            // FX_NOFOG (8) suppresses fog even without worldView.
            r.DrawMesh(mesh, id, [], fog: new(Vector3.One, -5, 5), lightingDrawState: new(1 | 8, 0));
            // Masked flag on a null texture slot must not discard fragments.
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, id, [new(null, Blend: 2, Masked: true)], materialColor: new(0, 1, 0, 0.25f), lightingDrawState: new(1, 0));
            Assert.True(r.ReadPixelForTesting(64, 64).G > 200);
        });
    }

    [VulkanGpuFact]
    public void DrawTextureRegions_validates_and_clips_source_rects()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            var pixels = new byte[4 * 4 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 200;
                pixels[i + 1] = 80;
                pixels[i + 2] = 40;
                pixels[i + 3] = 255;
            }
            using var tex = r.CreateTexture(4, 4, pixels);

            Assert.Throws<ArgumentNullException>(() => r.DrawTextureRegions(null!, []));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [new(0, 0, 0, 4, 0, 0, 16, 16)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [new(0, 0, 4, -1, 0, 0, 16, 16)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [new(0, 0, 4, 4, float.NaN, 0, 16, 16)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [new(0, 0, 4, 4, 0, 0, 0, 16)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [new(0, 0, 4, 4, 0, 0, 16, float.PositiveInfinity)]));
            Assert.Throws<ArgumentOutOfRangeException>(() => r.DrawTextureRegions(tex, [], tint: new(2, 0, 0, 1)));

            r.Clear(0, 0, 0);
            // Completely outside source: skipped without error.
            r.DrawTextureRegions(tex, [new(10, 10, 4, 4, 0, 0, 64, 64)]);
            Assert.Equal(0, r.ReadPixelForTesting(32, 32).R);

            // Partially outside source (negative X/Y and oversized W/H): clipped proportionally.
            r.DrawTextureRegions(tex, [new(-2, -2, 8, 8, 0, 0, 64, 64)], alphaBlend: false);
            var corner = r.ReadPixelForTesting(1, 1);
            var center = r.ReadPixelForTesting(32, 32);
            var outside = r.ReadPixelForTesting(62, 62);
            Assert.Equal(0, corner.R);
            Assert.Equal(200, center.R);
            Assert.Equal(0, outside.R);
        });
    }

    [VulkanGpuFact]
    public void Texture_ContentVersion_increments_on_content_writes()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            using var tex = r.CreateMutableTexture(8, 8);
            Assert.Equal(0, tex.ContentVersion);

            r.ClearTexture(tex, 1f, 0f, 0f, 1f, clearColor: false, clearDepth: false);
            Assert.Equal(0, tex.ContentVersion);

            r.ClearTexture(tex, 1f, 0f, 0f, 1f);
            Assert.Equal(1, tex.ContentVersion);

            r.UpdateTexturePixels(tex, 0, 0, 1, 1, [0, 255, 0, 255]);
            Assert.Equal(2, tex.ContentVersion);

            using var src = r.CreateTexture(8, 8, new byte[8 * 8 * 4]);
            r.CopyTextureRegion(src, tex, 0, 0, 0, 0, 4, 4);
            Assert.Equal(3, tex.ContentVersion);

            r.DrawTextureRegions(src, [], destination: tex);
            Assert.Equal(3, tex.ContentVersion);

            r.DrawTextureRegion(src, 0, 0, 4, 4, 0, 0, 4, 4, destination: tex);
            Assert.Equal(4, tex.ContentVersion);

            r.SetSceneTarget(tex);
            r.Clear(0f, 0f, 1f, clearColor: true, clearDepth: false);
            Assert.Equal(5, tex.ContentVersion);

            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
            r.DrawMesh(mesh, Matrix4x4.Identity, [], lightingDrawState: new(1, 0));
            Assert.Equal(6, tex.ContentVersion);
            r.SetSceneTarget(null);
        });
    }

    [VulkanGpuFact]
    public void ApplyGammaRamp_is_noop_in_windowed_mode_and_exercises_gdi_ramp_in_fullscreen()
    {
        VulkanTestHost.WithRenderer(128, 96, (r, _) =>
        {
            var identity = new float[256];
            for (var i = 0; i < 256; i++) identity[i] = i;

            Assert.Throws<ArgumentException>(() => r.ApplyGammaRamp(identity[..128], identity, identity, false));
            Assert.Equal(D3D11GammaApplyStatus.WindowedNoOp, r.ApplyGammaRamp(identity, identity, identity, isFullscreen: false));
            Assert.Equal(D3D11GammaApplyStatus.WindowedNoOp, r.LastGammaStatus);

            var fsStatus = r.ApplyGammaRamp(identity, identity, identity, isFullscreen: true);
            Assert.Contains(fsStatus, new[]
            {
                D3D11GammaApplyStatus.Applied,
                D3D11GammaApplyStatus.NotAvailable,
                D3D11GammaApplyStatus.NoOutput,
            });
            r.ResetGammaRampIfApplied();
        });
    }

    [Fact]
    public void Win32GammaRamp_builder_clamps_and_scales_256_entries()
    {
        var red = new float[256];
        var green = new float[256];
        var blue = new float[256];
        for (var i = 0; i < 256; i++)
        {
            red[i] = i;
            green[i] = i == 0 ? -10f : i == 255 ? 300f : 127.5f;
            blue[i] = float.NaN;
        }
        unsafe
        {
            var ramp = VulkanRenderer.BuildWin32GammaRamp(red, green, blue);
            Assert.Equal((ushort)0, ramp.Red[0]);
            Assert.Equal((ushort)32896, ramp.Red[128]);
            Assert.Equal((ushort)65535, ramp.Red[255]);
            Assert.Equal((ushort)0, ramp.Green[0]);
            Assert.Equal((ushort)65535, ramp.Green[255]);
            Assert.Equal((ushort)0, ramp.Blue[10]);
        }
    }

    [VulkanGpuFact]
    public void AlphaOnly_and_diffuse_lighting_clamp_match_d3d11()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
            // Red texel with alpha=128 (0.5): AlphaOnly must force RGB to white and keep alpha.
            using var tex = r.CreateTexture(1, 1, [255, 0, 0, 128]);
            r.Clear(0, 0, 1);
            r.DrawMesh(mesh, Matrix4x4.Identity, [new(tex, Blend: 2, UseAlpha: true, AlphaOnly: true)],
                alphaBlend: true, materialColor: new(0, 1, 0, 1), lightingDrawState: new(1, 0, Blend: 1));
            var px = r.ReadPixelForTesting(32, 32);
            Assert.InRange(px.R, (byte)0, (byte)2);
            Assert.InRange(px.G, (byte)126, (byte)130);
            Assert.InRange(px.B, (byte)125, (byte)129);

            // Two bright directional lights pointing toward the quad (+Z normal in LH vs -Z normal on quad):
            // diffuse.rgb * illumination must clamp to 1.0 before modulating a 0.5 grey texture.
            using var grey = r.CreateTexture(1, 1, [128, 128, 128, 255]);
            D3D11Light[] lights =
            [
                new(1, Vector3.Zero, new(0, 0, 1), new(3, 3, 3), 0, 0, 0, 0),
                new(1, Vector3.Zero, new(0, 0, 1), new(3, 3, 3), 0, 0, 0, 0),
            ];
            r.SetSceneLighting(Vector3.Zero, new(0, 0, -2), lights);
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, Matrix4x4.Identity, [new(grey, Blend: 2)],
                materialColor: Vector4.One, lightingDrawState: new(0, 0));
            var lit = r.ReadPixelForTesting(32, 32);
            Assert.InRange(lit.R, (byte)126, (byte)130);
            Assert.InRange(lit.G, (byte)126, (byte)130);
            Assert.InRange(lit.B, (byte)126, (byte)130);
        });
    }

    [VulkanGpuFact]
    public void Cross_thread_and_disposed_access_throw()
    {
        VulkanRenderer? captured = null;
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            captured = r;
            Exception? bg = null;
            var thread = new Thread(() =>
            {
                try { r.Clear(0, 0, 0); }
                catch (Exception ex) { bg = ex; }
            });
            thread.Start();
            thread.Join();
            Assert.IsType<InvalidOperationException>(bg);
        });
        Assert.Throws<ObjectDisposedException>(() => captured!.Clear(0, 0, 0));
    }
}
