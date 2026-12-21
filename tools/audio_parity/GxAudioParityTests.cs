using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class GxAudioParityTests(ITestOutputHelper output)
{
    private static readonly Dictionary<string, (int Milliseconds, int Tolerance)> Durations = new()
    {
        ["OneShot_wav_22k_ms"] = (1000, 180),
        ["OneShot_wav_2x_pitch_ms"] = (500, 150),
        ["OneShot_wav_44k_stereo_ms"] = (500, 150)
    };

    [Blitz3DHomeTheory]
    [InlineData("gxaudio_parity.bb", "parity_result.txt")]
    [InlineData("gxaudio_3d_parity.bb", "parity_3d_result.txt")]
    public async Task Compare_native_Blitz3D_and_BlitzCS(string fixture, string captureFile)
    {
        var repo = FindRepository();
        var home = Path.GetFullPath(Environment.GetEnvironmentVariable("BLITZ3D_HOME")!);
        var work = Path.Combine(repo, "artifacts", "tmp", $"gx-audio-{Guid.NewGuid():N}");
        var catalog = Path.Combine(work, "catalog");
        var managed = PrepareFixture("blitzcs");
        var original = PrepareFixture("original");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "fmodcore.dll"), Path.Combine(managed, "fmodcore.dll"));
        var compiler = Path.Combine(home, "bin", "blitzcc.exe");
        var configuration = typeof(GxAudioParityTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var generator = Path.Combine(repo, "tools", "GenerateWindowsRuntimeCatalog", "bin", configuration, "net10.0", "GenerateWindowsRuntimeCatalog.dll");
        var cli = Path.Combine(repo, "src", "BlitzCS.CLI", "bin", configuration, "net10.0", "BlitzCS.CLI.dll");

        output.WriteLine($"Captures and process logs: {work}");
        await Run("dotnet", repo, "catalog", generator, catalog);
        await Run("dotnet", managed, "blitzcs", cli, "run", fixture, "--externals", Path.Combine(catalog, "Win64.json"));
        var actual = ReadCapture(managed, captureFile);
        var required = fixture == "gxaudio_3d_parity.bb"
            ? new[] { "CreateListener_nonzero", "Load3DSound_wav_nonzero", "EmitSound_nonzero", "EmitSound_playing" }
            : new[] { "PlaySound_wav_nonzero", "LoadSound_ogg_nonzero", "LoadSound_mp3_nonzero",
                "PlayMusic_wav_nonzero", "PlayMusic_ogg_nonzero", "PlayMusic_mp3_nonzero", "PlayMusic_mod_nonzero" };
        foreach (var key in required)
            Assert.True(actual.TryGetValue(key, out var observation) && observation != 0, $"BlitzCS failed {key}.");
        if (fixture == "gxaudio_parity.bb")
        {
            foreach (var (key, (milliseconds, tolerance)) in Durations)
            {
                Assert.True(actual.TryGetValue(key, out var observed), $"BlitzCS did not record {key}.");
                output.WriteLine($"{key}: BlitzCS={observed} ms");
                Assert.InRange(observed, milliseconds - tolerance, milliseconds + tolerance);
            }
        }
        output.WriteLine($"BlitzCS recorded {actual.Count} observations");
        await Run(compiler, original, "compile", "+q", "-o", "fixture.exe", fixture);
        await Run(Path.Combine(original, "fixture.exe"), original, "original");
        var expected = ReadCapture(original, captureFile);

        var differences = new List<string>();
        var keys = expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal).ToArray();
        foreach (var key in keys)
        {
            var hasExpected = expected.TryGetValue(key, out var want);
            var hasActual = actual.TryGetValue(key, out var got);
            var match = hasExpected && hasActual && want == got;
            if (hasExpected && hasActual && Durations.TryGetValue(key, out var duration))
            {
                match = Math.Abs(want - duration.Milliseconds) <= duration.Tolerance
                    && Math.Abs(got - duration.Milliseconds) <= duration.Tolerance
                    && Math.Abs(want - got) <= duration.Tolerance;
                output.WriteLine($"{key}: original={want} ms BlitzCS={got} ms");
            }
            if (!match)
                differences.Add($"{key}: original={(hasExpected ? want.ToString() : "<missing>")}, BlitzCS={(hasActual ? got.ToString() : "<missing>")}");
        }
        output.WriteLine($"{keys.Length - differences.Count}/{keys.Length} observations matched");
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));

        string PrepareFixture(string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(work, name)).FullName;
            File.Copy(Path.Combine(repo, "tools", "audio_parity", fixture), Path.Combine(dir, fixture));
            foreach (var asset in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fmod375", "fixtures")))
                File.Copy(asset, Path.Combine(dir, Path.GetFileName(asset)));
            return dir;
        }

        async Task Run(string executable, string directory, string log, params string[] arguments)
        {
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            start.Environment["blitzpath"] = home;
            start.Environment["PATH"] = string.Join(Path.PathSeparator,
                Path.Combine(repo, "artifacts", "native", "sdl3", "win-x64"),
                Path.Combine(repo, "native", "fmod", "win-x64"),
                start.Environment["PATH"]);
            using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {executable}.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var timedOut = false;
            var windowTitle = "";
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                if (!process.HasExited)
                {
                    windowTitle = process.MainWindowTitle;
                    process.Kill(entireProcessTree: true);
                }
                await process.WaitForExitAsync();
            }
            var diagnostics = $"{await stdout}\n{await stderr}";
            File.WriteAllText(Path.Combine(work, log + ".log"), diagnostics);
            Assert.False(timedOut, $"{executable} timed out after 30 s in {directory}. Window title: '{windowTitle}'.\n{diagnostics}");
            Assert.True(process.ExitCode == 0, $"{executable} exited {process.ExitCode} in {directory}.\n{diagnostics}");
        }
    }

    private static Dictionary<string, int> ReadCapture(string directory, string name)
    {
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(Path.Combine(directory, name)))
        {
            var pair = line.Split('=', 2);
            Assert.True(pair.Length == 2 && pair[0].Length != 0, $"Invalid observation: {line}");
            values.Add(pair[0], int.Parse(pair[1], CultureInfo.InvariantCulture));
        }
        Assert.True(values.Remove("complete", out var complete) && complete == 1);
        Assert.NotEmpty(values);
        return values;
    }

    private static string FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "BlitzCS.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate BlitzCS.slnx above test output.");
    }
}
