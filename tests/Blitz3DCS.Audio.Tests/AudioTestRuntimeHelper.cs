using System.Diagnostics;

namespace Blitz3DCS.Audio.Tests;

internal static class AudioTestRuntimeHelper
{
    internal static string ExpectedFmodFileName => OperatingSystem.IsWindows() ? "fmodcore.dll" : "libfmod.so";

    internal static string ResolveFmodRuntimePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Path.Combine(AppContext.BaseDirectory, ExpectedFmodFileName);
            if (File.Exists(local)) return local;
            throw new FileNotFoundException($"FMOD Core runtime is required by this integration test. Expected '{local}'.", local);
        }

        string[] candidates = ["/usr/lib64/libfmod.so", "/usr/lib/x86_64-linux-gnu/libfmod.so"];
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("FMOD Core runtime (libfmod.so) is required by this integration test.");
    }

    internal static ProcessStartInfo CreateProgramStartInfo(string outputAssembly, string workingDirectory)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (OperatingSystem.IsWindows())
        {
            var cliPath = Path.Combine(AppContext.BaseDirectory, "BlitzCS.CLI.dll");
            if (!File.Exists(cliPath))
                throw new FileNotFoundException($"BlitzCS.CLI.dll was not found beside the test assembly at '{cliPath}'.", cliPath);
            start.ArgumentList.Add(cliPath);
            start.ArgumentList.Add("run");
        }
        start.ArgumentList.Add(outputAssembly);
        return start;
    }
}
