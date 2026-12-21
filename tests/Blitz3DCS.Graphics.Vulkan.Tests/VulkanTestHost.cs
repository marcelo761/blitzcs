using System.Numerics;
using Blitz3DCS.Graphics.D3D11;
using Blitz3DCS.Windowing;
using Xunit;

namespace Blitz3DCS.Graphics.Vulkan.Tests;

[CollectionDefinition("VulkanGpu", DisableParallelization = true)]
public sealed class VulkanGpuCollection;

internal sealed class VulkanGpuFactAttribute : FactAttribute
{
    public VulkanGpuFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("BLITZCS_RUN_VK_TESTS") != "1")
            Skip = "Requires a Windows Vulkan display and BLITZCS_RUN_VK_TESTS=1.";
    }
}

internal static class VulkanTestHost
{
    public static bool ExpectValidation =>
        Environment.GetEnvironmentVariable("BLITZCS_VK_VALIDATION_STRICT") == "1" ||
        Environment.GetEnvironmentVariable("BLITZCS_VK_DEBUG") is { Length: > 0 } v && v != "0";

    public static void WithRenderer(int width, int height, Action<VulkanRenderer, WindowHost> test, string title = "BlitzCS Vulkan Test")
    {
        VulkanRenderer.ResetValidationCounts();
        LegacyInput.OpenWindow(width, height, title);
        var window = LegacyInput.CurrentWindow;
        try
        {
            using (var renderer = new VulkanRenderer(width, height, title, window))
            {
                if (ExpectValidation)
                    Assert.Equal(2, VulkanRenderer.ValidationActiveMode);
                test(renderer, window);
            }
        }
        finally
        {
            LegacyInput.CloseWindow();
        }
        if (ExpectValidation)
        {
            var (errors, warnings) = VulkanRenderer.GetValidationCounts();
            Assert.Equal(0, errors);
            Assert.Equal(0, warnings);
        }
    }

    public static D3D11Mesh MakeFullscreenQuad(VulkanRenderer r, Vector4? color = null, Vector3? normal = null)
    {
        var c = color ?? Vector4.One;
        var n = normal ?? new Vector3(0, 0, -1);
        D3D11Vertex[] v =
        [
            new(new(-1, -1, 0.5f), c, n, new(0, 1), new(0, 1)),
            new(new(-1,  1, 0.5f), c, n, new(0, 0), new(0, 0)),
            new(new( 1,  1, 0.5f), c, n, new(1, 0), new(1, 0)),
            new(new( 1, -1, 0.5f), c, n, new(1, 1), new(1, 1)),
        ];
        uint[] i = [0, 1, 2, 0, 2, 3];
        return r.CreateMesh(v, i);
    }
}
