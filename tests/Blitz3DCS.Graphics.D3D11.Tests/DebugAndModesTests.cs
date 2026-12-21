using System.Numerics;
using Blitz3DCS.Graphics.D3D11;
using Blitz3DCS.Windowing;
using SharpGen.Runtime;
using Xunit;

namespace Blitz3DCS.Graphics.D3D11.Tests;

[Collection(SdlWindowCollection.Name)]
public sealed class DebugAndModesTests
{
    [Fact]
    public void Present_result_classifier_distinguishes_device_lost_and_occlusion()
    {
        Assert.True(D3D11Renderer.IsDeviceLostResult(new Result(unchecked((int)0x887A0005)))); // DXGI_ERROR_DEVICE_REMOVED
        Assert.True(D3D11Renderer.IsDeviceLostResult(new Result(unchecked((int)0x887A0007)))); // DXGI_ERROR_DEVICE_RESET
        Assert.False(D3D11Renderer.IsDeviceLostResult(new Result(unchecked((int)0x087A0001)))); // DXGI_STATUS_OCCLUDED
        Assert.False(D3D11Renderer.IsDeviceLostResult(Result.Ok));

        Assert.True(D3D11Renderer.IsOccludedResult(new Result(unchecked((int)0x087A0001)))); // DXGI_STATUS_OCCLUDED
        Assert.False(D3D11Renderer.IsOccludedResult(Result.Ok));
        Assert.False(D3D11Renderer.IsOccludedResult(new Result(unchecked((int)0x887A0005))));
    }

    [Fact]
    public void Gamma_control_builder_interpolates_and_clamps_256_entry_ramps()
    {
        var red = new float[256];
        var green = new float[256];
        var blue = new float[256];
        for (var i = 0; i < 256; i++)
        {
            red[i] = i;
            green[i] = i * 0.5f;
            blue[i] = 255f - i;
        }
        red[128] = 300f;
        green[0] = -10f;

        float[] positions = [0f, 0.5f, 1f];
        var control = D3D11Renderer.BuildDxgiGammaControl(red, green, blue, 3, positions);
        Assert.Equal(1027 * 12, System.Runtime.CompilerServices.Unsafe.SizeOf<DxgiGammaControl>());
        Assert.Equal(1f, control.ScaleR);
        Assert.Equal(0f, control.OffsetB);
        var e0 = control.GetEntry(0);
        var e1 = control.GetEntry(1);
        var e2 = control.GetEntry(2);
        Assert.Equal(0f, e0.R, 4);
        Assert.Equal(0f, e0.G, 4);
        Assert.Equal(1f, e0.B, 4);
        // 0.5 * 255 = 127.5 -> midpoint of red[127]=127 and red[128]=300 => 213.5/255
        Assert.Equal(213.5f / 255f, e1.R, 4);
        Assert.Equal(1f, e2.R, 4);
        Assert.Equal(0.5f, e2.G, 4);
        Assert.Equal(0f, e2.B, 4);

        Assert.True(D3D11Renderer.IsGammaUnavailableResult(new Result(unchecked((int)0x887A0022)))); // DXGI_ERROR_NOT_CURRENTLY_AVAILABLE
        Assert.True(D3D11Renderer.IsGammaUnavailableResult(new Result(unchecked((int)0x887A0004)))); // DXGI_ERROR_UNSUPPORTED
        Assert.True(D3D11Renderer.IsGammaUnavailableResult(new Result(unchecked((int)0x80070005)))); // E_ACCESSDENIED
        Assert.True(D3D11Renderer.IsGammaUnavailableResult(new Result(unchecked((int)0x887A0001)))); // DXGI_ERROR_INVALID_CALL
        Assert.False(D3D11Renderer.IsGammaUnavailableResult(Result.Ok));
    }

    [WindowsD3D11SmokeFact]
    public void ApplyGammaRamp_is_noop_in_windowed_mode_and_exercises_dxgi_output_path_in_fullscreen()
    {
        var ramp = new float[256];
        for (var i = 0; i < 256; i++) ramp[i] = i;

        using var renderer = new D3D11Renderer(128, 96, "Blitz3DCS gamma path smoke");
        Assert.Equal(D3D11GammaApplyStatus.WindowedNoOp, renderer.ApplyGammaRamp(ramp, ramp, ramp, isFullscreen: false));
        Assert.Equal(D3D11GammaApplyStatus.WindowedNoOp, renderer.LastGammaStatus);

        var fsStatus = renderer.ApplyGammaRamp(ramp, ramp, ramp, isFullscreen: true);
        Assert.Contains(fsStatus, new[]
        {
            D3D11GammaApplyStatus.Applied,
            D3D11GammaApplyStatus.NotAvailable,
            D3D11GammaApplyStatus.NoOutput,
        });
        renderer.ResetGammaRampIfApplied();
    }

    [WindowsD3D11SmokeFact]
    public void Dispose_releases_every_owned_com_object_including_blit_pipeline_and_debug_layer_is_clean()
    {
        var previousDebug = Environment.GetEnvironmentVariable("BLITZCS_D3D11_DEBUG");
        Environment.SetEnvironmentVariable("BLITZCS_D3D11_DEBUG", "1");
        try
        {
            var renderer = new D3D11Renderer(128, 96, "Blitz3DCS D3D11 leak & debug check");
            var debugEnabled = renderer.DebugLayerEnabled;

            // Exercise every pipeline/resource path that allocates COM objects lazily.
            renderer.Clear(0.1f, 0.2f, 0.3f);
            renderer.SetViewport(16, 12, 96, 72);
            renderer.ClearViewport(0.4f, 0.2f, 0.1f, clearColor: true, clearDepth: true);
            renderer.SetViewport(0, 0, 128, 96);

            var tri = new[]
            {
                new D3D11Vertex(new Vector3(-0.5f, -0.5f, 0.5f), Vector4.One),
                new D3D11Vertex(new Vector3(0, 0.5f, 0.5f), Vector4.One),
                new D3D11Vertex(new Vector3(0.5f, -0.5f, 0.5f), Vector4.One),
            };
            using var mesh = renderer.CreateMesh(tri, [0, 1, 2]);
            using var dyn = renderer.CreateDynamicMesh(tri, [0, 1, 2]);
            using var tex = renderer.CreateMutableTexture(16, 16, mipmaps: true, depth: true);
            using var cube = renderer.CreateCubeTexture(8, 8);
            renderer.ClearTexture(tex, 0.5f, 0.2f, 0.8f, 1f);
            renderer.SetSceneTarget(tex);
            renderer.DrawMesh(mesh, Matrix4x4.Identity, [], lightingDrawState: new D3D11LightingDrawState(Effects: 16, Shininess: 0, Blend: 2, DepthMode: 1, Wireframe: true));
            renderer.FlippedWinding = true;
            renderer.DrawMesh(mesh, Matrix4x4.Identity, [], lightingDrawState: new D3D11LightingDrawState(Effects: 0, Shininess: 0.5f, Blend: 3, DepthMode: 2, Wireframe: true));
            renderer.FlippedWinding = false;
            renderer.SetSceneTarget(null);

            renderer.BlitClip = BlitClip.Rectangle(4, 4, 64, 48);
            renderer.DrawTextureRegion(tex, 0, 0, 16, 16, 0, 0, 32, 32);
            renderer.DrawTextureRegion(tex, 0, 0, 16, 16, 0, 0, 16, 16, destination: tex);
            renderer.BlitClip = default;

            renderer.DrawMesh(dyn, Matrix4x4.Identity, [new D3D11TextureLayer(cube, Blend: 2, TexGen: 3)]);
            _ = renderer.FrontBuffer;
            renderer.Present(vsync: false);
            renderer.PresentFrontBuffer();

            renderer.SetAntialias(true);
            renderer.Resize(160, 120);
            renderer.Clear(0, 0, 0);
            renderer.DrawTriangles(tri, [0, 1, 2], Matrix4x4.Identity);
            renderer.Present(vsync: false);
            renderer.SetAntialias(false);

            Assert.False(renderer.IsDeviceLost);
            var vidMem = renderer.QueryVideoMemory();
            Assert.True(vidMem.Total > 0);

            if (debugEnabled)
            {
                var (errors, warnings, messages) = renderer.DrainDebugMessages();
                Assert.True(errors == 0 && warnings == 0,
                    $"D3D11 debug layer reported {errors} error(s), {warnings} warning(s):\n{string.Join("\n", messages)}");
            }

            renderer.Dispose();
            var unreleased = renderer.ListUnreleasedFieldsForTesting();
            Assert.Empty(unreleased);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BLITZCS_D3D11_DEBUG", previousDebug);
        }
    }

    [WindowsD3D11SmokeFact]
    public void Repeated_resize_and_recreate_with_front_buffer_and_msaa_works_cleanly()
    {
        using var window = new WindowHost(1, 1, "resize cycle smoke");
        for (var i = 0; i < 4; i++)
        {
            using var renderer = new D3D11Renderer(160 + i * 32, 120 + i * 24, "resize cycle smoke", window);
            _ = renderer.FrontBuffer;
            renderer.SetAntialias((i & 1) == 0);
            renderer.Clear(0.2f * i, 0.3f, 0.5f);
            renderer.Resize(200 + i * 16, 150 + i * 16);
            renderer.Clear(0.1f, 0.6f, 0.2f);
            var px = renderer.ReadPixelForTesting(4, 4);
            Assert.InRange(px.G, (byte)151, (byte)155);
            renderer.Present(vsync: false);
            renderer.Dispose();
            Assert.Empty(renderer.ListUnreleasedFieldsForTesting());
        }
    }

    private sealed class WindowsD3D11SmokeFactAttribute : FactAttribute
    {
        public WindowsD3D11SmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11 is a Windows-only runtime.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the real device/window smoke test.";
        }
    }
}
