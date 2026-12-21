using System.Text.Json;
using Blitz3DCS.Engine.Windows;

namespace VulkanParity;

internal static class Program
{
    public const int Width = 128;
    public const int Height = 128;

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: VulkanParityRunner <output-dir> [filter] [--bench]");
            return 2;
        }

        var outDir = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(outDir);

        if (args.Contains("--bench", StringComparer.OrdinalIgnoreCase))
            return RunBenchmarks(outDir);

        var filter = args.Length >= 2 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : null;
        var scenes = ParityScenes.All;
        if (filter is not null)
            scenes = scenes.Where(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        var backend = "unknown";
        var results = new List<SceneResult>();
        var failures = 0;

        foreach (var scene in scenes)
        {
            try
            {
                byte[] pixels;
                try
                {
                    LegacyGraphics.Graphics3D(Width, Height, 0, 2);
                    backend = LegacyGraphics.GfxDriverName(1);
                    pixels = scene.Run(Width, Height);
                }
                finally
                {
                    CloseScene();
                }
                var path = Path.Combine(outDir, scene.Name + ".rgba");
                File.WriteAllBytes(path, pixels);
                results.Add(new SceneResult(scene.Name, true, null));
                Console.WriteLine($"OK   [{backend}] {scene.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                results.Add(new SceneResult(scene.Name, false, ex.Message));
                Console.Error.WriteLine($"FAIL [{backend}] {scene.Name}: {ex.Message}");
            }
        }

        var summary = new RunSummary(backend, Width, Height, results.Count, failures, results);
        File.WriteAllText(Path.Combine(outDir, "manifest.json"),
            JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"Done [{backend}]: {results.Count - failures}/{results.Count} scenes succeeded, {failures} failed.");
        return failures == 0 ? 0 : 1;
    }

    private static int RunBenchmarks(string outDir)
    {
        var results = new List<BenchResult>();
        string backend = "unknown";
        foreach (var (name, run) in ParityBenchmarks.All)
        {
            try
            {
                LegacyGraphics.Graphics3D(1280, 720, 0, 2);
                backend = LegacyGraphics.GfxDriverName(1);
                var (pass1Ms, pass2Ms, frames) = run();
                results.Add(new BenchResult(name, pass1Ms, pass2Ms, frames));
                Console.WriteLine($"BENCH [{backend}] {name}: pass1={pass1Ms:F1}ms pass2={pass2Ms:F1}ms ({frames} frames)");
            }
            finally
            {
                CloseScene();
            }
        }

        File.WriteAllText(Path.Combine(outDir, "bench.json"),
            JsonSerializer.Serialize(new { backend, results }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static void CloseScene()
    {
        try { LegacyGraphics.ClearWorld(1, 1, 1); }
        finally { LegacyGraphics.EndGraphics(); }
    }

    internal static byte[] ReadBackbufferRgba(int width, int height)
    {
        var buffer = LegacyGraphics.BackBuffer();
        LegacyGraphics.LockBuffer(buffer);
        try
        {
            var data = new byte[width * height * 4];
            var o = 0;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var argb = unchecked((uint)LegacyGraphics.ReadPixelFast(x, y, buffer));
                    data[o++] = (byte)((argb >> 16) & 0xff);
                    data[o++] = (byte)((argb >> 8) & 0xff);
                    data[o++] = (byte)(argb & 0xff);
                    data[o++] = (byte)((argb >> 24) & 0xff);
                }
            }
            return data;
        }
        finally
        {
            LegacyGraphics.UnlockBuffer(buffer);
        }
    }

    private sealed record SceneResult(string Name, bool Ok, string? Error);
    private sealed record RunSummary(string Backend, int Width, int Height, int Total, int Failures, List<SceneResult> Scenes);
    private sealed record BenchResult(string Name, double Pass1Ms, double Pass2Ms, int Frames);
}
