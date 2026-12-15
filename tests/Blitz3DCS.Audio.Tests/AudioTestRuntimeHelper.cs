using System.Diagnostics;

namespace Blitz3DCS.Audio.Tests;

internal static class AudioTestRuntimeHelper
{
    internal static string ExpectedSdlFileName => OperatingSystem.IsWindows() ? "SDL3.dll" : "libSDL3.so.0";
    internal static string ExpectedSndfileFileName => OperatingSystem.IsWindows() ? "sndfile.dll" : "libsndfile.so.1";

    internal static string ResolveSdl3RuntimePath() => ResolveNativeLibrary(
        ExpectedSdlFileName,
        ["/usr/lib64/libSDL3.so.0", "/usr/lib/x86_64-linux-gnu/libSDL3.so.0"],
        "SDL3 runtime is required by this integration test.");

    internal static string ResolveSndfileRuntimePath() => ResolveNativeLibrary(
        ExpectedSndfileFileName,
        ["/usr/lib64/libsndfile.so.1", "/usr/lib/x86_64-linux-gnu/libsndfile.so.1"],
        "libsndfile runtime is required by this integration test.");

    internal static ProcessStartInfo CreateProgramStartInfo(string outputAssembly, string workingDirectory, string sdlAudioDriver)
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
        start.Environment["SDL_AUDIODRIVER"] = sdlAudioDriver;
        return start;
    }

    private static string ResolveNativeLibrary(string windowsFileName, string[] linuxCandidates, string missingMessage)
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Path.Combine(AppContext.BaseDirectory, windowsFileName);
            if (File.Exists(local))
                return local;
            throw new FileNotFoundException($"{missingMessage} Expected '{local}'.", local);
        }

        return linuxCandidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException(missingMessage);
    }
}
