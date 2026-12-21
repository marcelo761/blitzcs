using System.Numerics;
using System.Runtime.InteropServices;
using Blitz3DCS.Graphics.D3D11;
using Xunit;

namespace Blitz3DCS.Graphics.Vulkan.Tests;

[Collection("VulkanGpu")]
public sealed class VulkanRobustnessTests
{
    [DllImport("SDL3")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_MinimizeWindow(nint window);
    [DllImport("SDL3")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_RestoreWindow(nint window);
    [DllImport("SDL3")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_SyncWindow(nint window);
    [DllImport("SDL3")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_SetWindowFullscreen(
        nint window, [MarshalAs(UnmanagedType.I1)] bool fullscreen);
    [DllImport("SDL3")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_GetWindowSizeInPixels(nint window, out int width, out int height);

    private static void AssertSwapchainMatchesDrawable(VulkanRenderer renderer, nint window)
    {
        Assert.True(SDL_GetWindowSizeInPixels(window, out var width, out var height));
        Assert.Equal((width, height), renderer.GetSwapchainExtent());
    }

    [VulkanGpuFact]
    public void Repeated_open_close_cycles_leak_zero_vulkan_objects()
    {
        for (var cycle = 0; cycle < 10; cycle++)
        {
            VulkanTestHost.WithRenderer(160, 120, (r, _) =>
            {
                using var tex = r.CreateTexture(32, 32, new byte[32 * 32 * 4], mipmaps: true);
                using var rt = r.CreateMutableTexture(64, 64, mipmaps: false, depth: true);
                using var cube = r.CreateCubeTexture(16, 16);
                using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
                r.SetAntialias(true);
                r.Clear(0.1f, 0.2f, 0.3f);
                r.DrawMesh(mesh, Matrix4x4.Identity, [new(tex, Blend: 2)]);
                r.Present(vsync: false);
                r.SetAntialias(false);
                r.SetSceneTarget(rt);
                r.Clear(0.4f, 0.1f, 0.2f);
                r.DrawMesh(mesh, Matrix4x4.Identity, [new(cube, Blend: 2, TexGen: 3)]);
                r.SetSceneTarget(null);
                r.Present(vsync: true);
            });
        }
    }

    [VulkanGpuFact]
    public void Resize_minimize_restore_desktop_fullscreen_and_vsync_switching_are_clean()
    {
        VulkanTestHost.WithRenderer(320, 240, (r, window) =>
        {
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);

            // Dynamic Flip 0 <-> Flip 1 switching.
            for (var i = 0; i < 6; i++)
            {
                r.Clear(i % 2 == 0 ? 0.2f : 0.6f, 0.3f, 0.5f);
                r.DrawMesh(mesh, Matrix4x4.Identity, []);
                r.Present(vsync: i % 2 == 1);
            }

            // Resize sequence.
            foreach (var (w, h) in new[] { (480, 320), (200, 150), (320, 240) })
            {
                window.SetSize(w, h);
                r.Clear(0.2f, 0.5f, 0.3f);
                r.DrawMesh(mesh, Matrix4x4.Identity, []);
                r.Present(vsync: false);
                r.Present(vsync: true);
                AssertSwapchainMatchesDrawable(r, window.SdlHandle);
            }

            // Minimize & restore: presenting while minimized must not hang, crash, or emit validation errors.
            Assert.True(SDL_MinimizeWindow(window.SdlHandle));
            Assert.True(SDL_SyncWindow(window.SdlHandle));
            window.PumpEvents();
            for (var i = 0; i < 5; i++)
            {
                r.Clear(0.1f, 0.2f, 0.8f);
                r.DrawMesh(mesh, Matrix4x4.Identity, []);
                r.Present(vsync: true);
                r.Present(vsync: false);
            }
            Assert.True(SDL_RestoreWindow(window.SdlHandle));
            Assert.True(SDL_SyncWindow(window.SdlHandle));
            window.PumpEvents();
            r.Clear(0.7f, 0.2f, 0.2f);
            r.DrawMesh(mesh, Matrix4x4.Identity, []);
            r.Present(vsync: false);
            AssertSwapchainMatchesDrawable(r, window.SdlHandle);
            Assert.True(r.ReadPixelForTesting(160, 120).R > 160);

            // Desktop fullscreen exercises the swapchain without requiring an exclusive display mode.
            Assert.True(SDL_SetWindowFullscreen(window.SdlHandle, true));
            Assert.True(SDL_SyncWindow(window.SdlHandle));
            r.Clear(0.2f, 0.7f, 0.4f);
            r.Present(vsync: false);
            AssertSwapchainMatchesDrawable(r, window.SdlHandle);
            window.ExitFullscreen();
            r.Clear(0.3f, 0.3f, 0.7f);
            r.Present(vsync: true);
            Assert.False(r.IsDeviceLost);
        });
    }

    [VulkanGpuFact]
    public void Exclusive_display_mode_switch_recreates_the_swapchain()
    {
        VulkanTestHost.WithRenderer(320, 240, (r, window) =>
        {
            var modes = Blitz3DCS.Windowing.SdlWindowBackend.GetPrimaryDisplayModes();
            Assert.NotEmpty(modes);
            var mode = modes.FirstOrDefault(mode => mode is { Width: 1920, Height: 1080 }, modes[0]);
            window.EnterFullscreen(mode.Width, mode.Height);
            Assert.True(window.IsFullscreen);
            Assert.Equal((mode.Width, mode.Height), (window.ClientWidth, window.ClientHeight));
            r.Clear(0, 1, 0);
            r.Present(vsync: true);
            AssertSwapchainMatchesDrawable(r, window.SdlHandle);
            Assert.Equal(255, r.ReadPixelForTesting(160, 120).G);
            window.ExitFullscreen();
            r.Present(vsync: false);
            Assert.False(window.IsFullscreen);
        });
    }

    [VulkanGpuFact]
    public void Vertical_blank_wait_paces_frames_without_presenting()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            r.WaitForVerticalBlank();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 8; i++)
                r.WaitForVerticalBlank();
            Assert.InRange(elapsed.Elapsed.TotalMilliseconds, 4, 2000);
        });
    }

    [VulkanGpuFact]
    public void Adjacent_opaque_instances_keep_their_own_transforms_and_materials()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
            var state = new D3D11LightingDrawState(1, 0, DepthMode: 0);
            var halfWidth = Matrix4x4.CreateScale(0.5f, 1, 1);
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, halfWidth * Matrix4x4.CreateTranslation(-0.5f, 0, 0), [],
                materialColor: new(1, 0, 0, 1), lightingDrawState: state);
            r.DrawMesh(mesh, halfWidth * Matrix4x4.CreateTranslation(0.5f, 0, 0), [],
                materialColor: new(0, 1, 0, 1), lightingDrawState: state);

            var left = r.ReadPixelForTesting(16, 32);
            var right = r.ReadPixelForTesting(48, 32);
            Assert.Equal((255, 0), ((int)left.R, (int)left.G));
            Assert.Equal((0, 255), ((int)right.R, (int)right.G));
        });
    }

    [VulkanGpuFact]
    public void Msaa_toggle_preserves_backbuffer_contents()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            r.Clear(0.8f, 0.2f, 0.4f);
            r.SetAntialias(true);
            var afterOn = r.ReadPixelForTesting(64, 64);
            Assert.InRange(afterOn.R, 200, 208);
            Assert.InRange(afterOn.G, 48, 56);
            Assert.InRange(afterOn.B, 98, 106);

            using var greenTex = r.CreateTexture(2, 2, [0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255]);
            r.DrawTextureRegion(greenTex, 0, 0, 2, 2, 0, 0, 16, 16, alphaBlend: false);
            r.SetAntialias(false);
            var corner = r.ReadPixelForTesting(8, 8);
            Assert.True(corner.G > 240);
            var center = r.ReadPixelForTesting(64, 64);
            Assert.InRange(center.R, 200, 208);
        });
    }

    [VulkanGpuFact]
    public void Blend_modes_write_d3d11_matching_alpha_channel_to_render_target()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            using var rt = r.CreateMutableTexture(16, 16, mipmaps: false, depth: false);
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r);
            var id = Matrix4x4.Identity;

            // Additive (3): srcA = 0.5, dstA = 0.5 -> result A = srcA*srcA + dstA*1 = 0.75 (191).
            r.SetSceneTarget(rt);
            r.ClearTexture(rt, 0.2f, 0.2f, 0.2f, 0.5f);
            r.DrawMesh(mesh, id, [], materialColor: new(0.4f, 0.4f, 0.4f, 0.5f), lightingDrawState: new(1, 0, Blend: 3, DepthMode: 2));
            var addPx = r.ReadTexturePixel(rt, 8, 8);
            Assert.InRange(addPx.A, 189, 193);

            // Multiply (2): dstA = 0.5, srcA = 0.2 -> result A = srcA*1 + dstA*0 = 0.2 (51).
            r.ClearTexture(rt, 0.8f, 0.8f, 0.8f, 0.5f);
            r.DrawMesh(mesh, id, [], materialColor: new(0.5f, 0.5f, 0.5f, 0.2f), lightingDrawState: new(1, 0, Blend: 2, DepthMode: 2));
            var mulPx = r.ReadTexturePixel(rt, 8, 8);
            Assert.InRange(mulPx.A, 49, 53);

            // Alpha (1): srcA = 0.5, dstA = 0.4 -> result A = 0.5*0.5 + 0.4*0.5 = 0.45 (115) (D3D11 NonPremultiplied).
            r.ClearTexture(rt, 0.0f, 0.0f, 0.0f, 0.4f);
            r.DrawMesh(mesh, id, [], materialColor: new(1.0f, 0.0f, 0.0f, 0.5f), lightingDrawState: new(1, 0, Blend: 1, DepthMode: 2));
            var alphaPx = r.ReadTexturePixel(rt, 8, 8);
            Assert.InRange(alphaPx.A, 113, 117);
            r.SetSceneTarget(null);
        });
    }

    [VulkanGpuFact]
    public void Negative_fog_start_emissive_and_degenerate_normals_match_expected_colors()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            var id = Matrix4x4.Identity;
            using var mesh = VulkanTestHost.MakeFullscreenQuad(r, new(0.2f, 0.4f, 0.6f, 1f), Vector3.Zero);
            var wv = Matrix4x4.CreateTranslation(0, 0, 5);

            // Quad vertices are at z=0.5, so worldView z=5 gives depth=5.5.
            // Negative FogStart (-5) to FogEnd (15): visibility = (15 - 5.5) / 20 = 0.475 -> R=134, B=121.
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, id, [], materialColor: new(0, 0, 1, 1), fog: new(new(1, 0, 0), -5f, 15f), worldView: wv, lightingDrawState: new(1, 0));
            var fogPx = r.ReadPixelForTesting(32, 32);
            Assert.InRange(fogPx.R, 132, 136);
            Assert.InRange(fogPx.B, 119, 123);

            // Zero normal with directional light must produce finite ambient color (no NaN black/corrupt pixels).
            r.SetSceneLighting(new(0.25f, 0.5f, 0.75f), new(0, 0, -5), [new(1, Vector3.Zero, -Vector3.UnitZ, Vector3.One, 10, 1, 0, 0)]);
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, id, [], materialColor: Vector4.One, lightingDrawState: new(0, 1.0f));
            var litPx = r.ReadPixelForTesting(32, 32);
            Assert.InRange(litPx.R, 60, 68);
            Assert.InRange(litPx.G, 124, 132);
            Assert.InRange(litPx.B, 188, 196);
        });
    }

    [VulkanGpuFact]
    public void Streaming_mesh_partial_vertex_and_index_updates_do_not_crash()
    {
        VulkanTestHost.WithRenderer(64, 64, (r, _) =>
        {
            D3D11Vertex[] v =
            [
                new(new(-1, -1, 0.5f), new(0, 1, 0, 1), -Vector3.UnitZ, new(0, 1), new(0, 1)),
                new(new(-1,  1, 0.5f), new(0, 1, 0, 1), -Vector3.UnitZ, new(0, 0), new(0, 0)),
                new(new( 1,  1, 0.5f), new(0, 1, 0, 1), -Vector3.UnitZ, new(1, 0), new(1, 0)),
                new(new( 1, -1, 0.5f), new(0, 1, 0, 1), -Vector3.UnitZ, new(1, 1), new(1, 1)),
            ];
            uint[] idx = [0, 1, 2, 0, 2, 3];
            using var mesh = r.CreateResizableMesh(v, idx, 4, 6, resizable: true);

            // Force transition into streaming mode (streak >= 3 across presents).
            for (var f = 0; f < 6; f++)
            {
                Assert.True(r.TryUpdateResizableMesh(mesh, v, idx));
                r.Clear(0, 0, 0);
                r.DrawMesh(mesh, Matrix4x4.Identity, [], lightingDrawState: new(1 | 2, 0));
                r.Present(vsync: false);
            }

            // Now issue vertex-only update (indices null) and index-only update (vertices null).
            for (var k = 0; k < v.Length; k++) v[k] = new(v[k].Position, new(0, 0, 1, 1), v[k].Normal, v[k].TexCoord, v[k].TexCoord2);
            r.UpdateMeshVertices(mesh, v);
            r.UpdateResizableMeshIndices(mesh, idx);
            r.Clear(0, 0, 0);
            r.DrawMesh(mesh, Matrix4x4.Identity, [], lightingDrawState: new(1 | 2, 0));
            var px = r.ReadPixelForTesting(32, 32);
            Assert.True(px.B > 240 && px.G < 10);
        });
    }

    [VulkanGpuFact]
    public void Alpha_mip_texture_updates_and_short_lived_particle_meshes_preserve_pixels()
    {
        VulkanTestHost.WithRenderer(128, 128, (r, _) =>
        {
            // Mipmapped texture with transparent bright red border and pure white interior (SCP:CB color-key / red-dot check).
            const int size = 32;
            var pixels = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var o = (y * size + x) * 4;
                var border = x < 4 || x >= size - 4 || y < 4 || y >= size - 4;
                pixels[o] = border ? (byte)255 : (byte)220;
                pixels[o + 1] = border ? (byte)0 : (byte)220;
                pixels[o + 2] = border ? (byte)0 : (byte)220;
                pixels[o + 3] = border ? (byte)0 : (byte)255;
            }
            using var tex = r.CreateTexture(size, size, pixels, mipmaps: true);
            using var quad = VulkanTestHost.MakeFullscreenQuad(r);
            var id = Matrix4x4.Identity;

            r.Clear(0, 0, 0);
            r.DrawMesh(quad, id, [new(tex, Blend: 2, UseAlpha: true, Masked: true, ClampU: true, ClampV: true)], lightingDrawState: new(1, 0));
            var center = r.ReadPixelForTesting(64, 64);
            Assert.Equal(center.G, center.R);
            Assert.Equal(center.B, center.R);
            Assert.True(center.R > 200);

            // Subrect update on mipmapped texture must regenerate mips cleanly without red artifacts.
            var patch = new byte[8 * 8 * 4];
            for (var i = 0; i < patch.Length; i += 4)
            {
                patch[i] = 100;
                patch[i + 1] = 180;
                patch[i + 2] = 240;
                patch[i + 3] = 255;
            }
            r.UpdateTexturePixels(tex, 12, 12, 8, 8, patch);
            r.Clear(0, 0, 0);
            r.DrawMesh(quad, id, [new(tex, Blend: 2, ClampU: true, ClampV: true)], lightingDrawState: new(1, 0));
            var updated = r.ReadPixelForTesting(64, 64);
            Assert.True(updated.B > updated.G && updated.G > updated.R);

            // High-churn create/draw/dispose simulating SCP:CB smoke particle emitters.
            for (var i = 0; i < 200; i++)
            {
                using var pMesh = VulkanTestHost.MakeFullscreenQuad(r);
                r.DrawMesh(pMesh, id, [new(tex, Blend: 2, UseAlpha: true)],
                    materialColor: new(0.9f, 0.9f, 0.95f, 0.05f),
                    lightingDrawState: new(1, 0, Blend: 1, DepthMode: 1));
                if (i % 25 == 24) r.Present(vsync: false);
            }
            var particles = r.ReadPixelForTesting(64, 64);
            // Blending repeatedly approaches the tinted patch (90, 162, 228).
            // An 8-bit target can stop changing once a 0.05 blend moves a channel by less than half a step.
            Assert.InRange(particles.R, 89, 100);
            Assert.InRange(particles.G, 161, 172);
            Assert.InRange(particles.B, 227, 238);
        });
    }
}
