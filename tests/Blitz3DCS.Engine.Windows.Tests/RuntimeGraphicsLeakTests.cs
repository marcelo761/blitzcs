using System.Diagnostics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Engine.Windows.Tests;

/// <summary>
/// GPU and graphics-object leak tests for entities, meshes, surfaces, textures, images, brushes, fonts,
/// and repeated Graphics3D/EndGraphics mode switches on the native Windows renderer.
/// </summary>
[Collection("LegacyGraphics static state")]
public sealed class RuntimeGraphicsLeakTests(ITestOutputHelper output)
{
    private const long MaxManagedGrowthBytes = 16L * 1024 * 1024;
    private const long MaxPrivateGrowthBytes = 64L * 1024 * 1024;
    private const int MaxHandleGrowth = 48;

    private readonly record struct MemorySample(long ManagedBytes, long PrivateBytes, int Handles)
    {
        public static MemorySample Capture()
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            return new(GC.GetTotalMemory(true), proc.PrivateMemorySize64, proc.HandleCount);
        }
    }

    private void AssertStable(string name, int cycles, MemorySample before, MemorySample after)
    {
        var dManaged = after.ManagedBytes - before.ManagedBytes;
        var dPrivate = after.PrivateBytes - before.PrivateBytes;
        var dHandles = after.Handles - before.Handles;
        output.WriteLine($"{name} ({cycles} cycles): dManaged={dManaged:N0} B, dPrivate={dPrivate:N0} B, dHandles={dHandles}");
        Assert.True(dManaged < MaxManagedGrowthBytes, $"{name}: managed heap grew by {dManaged:N0} bytes.");
        Assert.True(dPrivate < MaxPrivateGrowthBytes, $"{name}: private bytes grew by {dPrivate:N0} bytes.");
        Assert.True(dHandles <= MaxHandleGrowth, $"{name}: OS handle count grew by {dHandles}.");
    }

    [D3D11SmokeFact]
    public void Entities_meshes_surfaces_textures_images_brushes_fonts_do_not_leak()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(320, 240, 0, 2);

            void Cycle(int index)
            {
                var pivot = LegacyScene.CreatePivot();
                var cam = LegacyGraphics.CreateCamera();
                var light = LegacyGraphics.CreateLight();
                var sprite = LegacyGraphics.CreateSprite();
                var cube = LegacyGraphics.CreateCube();
                var mesh = LegacyGraphics.CreateMesh();
                var surface = LegacyGraphics.CreateSurface(mesh);
                var v0 = LegacyGraphics.AddVertex(surface, 0, 0, 0);
                var v1 = LegacyGraphics.AddVertex(surface, 1, 0, 0);
                var v2 = LegacyGraphics.AddVertex(surface, 0, 1, 0);
                LegacyGraphics.AddTriangle(surface, v0, v1, v2);

                var tex = LegacyGraphics.CreateTexture(64, 64);
                var img = LegacyGraphics.CreateImage(64, 64);
                var brush = LegacyGraphics.CreateBrush(255, 128, 64);
                LegacyGraphics.BrushTexture(brush, tex);
                LegacyGraphics.PaintEntity(cube, brush);

                LegacyGraphics.FreeBrush(brush);
                LegacyGraphics.FreeBrush(brush);
                LegacyGraphics.FreeImage(img);
                LegacyGraphics.FreeImage(img);
                LegacyGraphics.FreeTexture(tex);
                LegacyGraphics.FreeTexture(tex);
                LegacyGraphics.FreeEntity(mesh);
                LegacyGraphics.FreeEntity(cube);
                LegacyGraphics.FreeEntity(sprite);
                LegacyGraphics.FreeEntity(light);
                LegacyGraphics.FreeEntity(cam);
                LegacyGraphics.FreeEntity(pivot);
                LegacyGraphics.FreeEntity(0);

                if (index % 2 == 0)
                {
                    var font = LegacyGraphics.LoadFont("Arial", 16);
                    Assert.NotEqual(0, font);
                    LegacyGraphics.FreeFont(font);
                    LegacyGraphics.FreeFont(font);
                }
            }

            for (var i = 0; i < 6; i++) Cycle(i);
            var before = MemorySample.Capture();
            const int cycles = 120;
            for (var i = 0; i < cycles; i++) Cycle(i);
            var after = MemorySample.Capture();

            AssertStable("GraphicsResources", cycles, before, after);
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    [D3D11SmokeFact]
    public void EndGraphics_disposes_surface_gpu_meshes_across_repeated_mode_switches()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            var camera = 0;
            var cube = 0;
            void Switch(int width, int height)
            {
                LegacyGraphics.Graphics3D(width, height, 0, 2);
                if (camera == 0)
                {
                    camera = LegacyGraphics.CreateCamera();
                    cube = LegacyGraphics.CreateCube();
                    LegacyScene.PositionEntity(cube, 0, 0, 5);
                }
                LegacyGraphics.Cls();
                LegacyGraphics.RenderWorld();
                LegacyGraphics.Flip(0);
                LegacyGraphics.EndGraphics();
            }

            Switch(320, 240);
            Switch(400, 300);
            var before = MemorySample.Capture();
            const int switches = 12;
            for (var i = 0; i < switches; i++)
                Switch(i % 2 == 0 ? 320 : 480, i % 2 == 0 ? 240 : 360);
            var after = MemorySample.Capture();

            AssertStable("GraphicsModeSwitches", switches, before, after);
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    private sealed class D3D11SmokeFactAttribute : FactAttribute
    {
        public D3D11SmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "D3D11/Vulkan leak tests require Windows.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run native graphics leak tests.";
        }
    }
}
