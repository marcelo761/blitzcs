using System.Reflection;
using System.Runtime.InteropServices;

namespace Blitz3DCS.Audio;

/// <summary>Maps P/Invoke names used by Blitz3DCS.Audio to packaged FMOD Core libraries.</summary>
internal static class NativeAudioImportResolver
{
    private static readonly object Gate = new();
    private static bool _installed;

    internal static void EnsureInstalled()
    {
        if (_installed) return;
        lock (Gate)
        {
            if (_installed) return;
            NativeLibrary.SetDllImportResolver(typeof(NativeAudioImportResolver).Assembly, Resolve);
            _installed = true;
        }
    }

    internal static string? WindowsFileName(string importName) => importName switch
    {
        "fmodcore" => "fmodcore.dll",
        _ => null,
    };

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (libraryName == "fmodcore" && NativeLibrary.TryLoad("libfmod.so", assembly, searchPath, out var unixHandle))
                return unixHandle;
            return 0;
        }
        var fileName = WindowsFileName(libraryName);
        if (fileName is null) return 0;

        if (AppContext.GetData("BLITZCS_PROGRAM_DIRECTORY") is string programDir && !string.IsNullOrWhiteSpace(programDir))
        {
            return LoadWindowsLibrary(fileName, Path.Combine(programDir, fileName));
        }

        // Bundled assemblies have no disk location. Use the host's native search paths,
        // which include the bundle's private extraction directory.
        if (assembly.Location.Length == 0 &&
            NativeLibrary.TryLoad(fileName, assembly, DllImportSearchPath.AssemblyDirectory, out var handle))
            return handle;

        var candidate = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(candidate))
        {
            return LoadWindowsLibrary(fileName, candidate);
        }

        var assemblyDir = string.IsNullOrEmpty(assembly.Location) ? null : Path.GetDirectoryName(assembly.Location);
        if (!string.IsNullOrEmpty(assemblyDir))
        {
            var besideAssembly = Path.Combine(assemblyDir, fileName);
            if (File.Exists(besideAssembly))
            {
                return LoadWindowsLibrary(fileName, besideAssembly);
            }
        }

        return LoadWindowsLibrary(fileName, candidate);
    }

    private static nint LoadWindowsLibrary(string fileName, string path)
    {
        try
        {
            return NativeLibrary.Load(path);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException)
        {
            throw new DllNotFoundException(
                $"Could not load the packaged {fileName} audio runtime at '{path}'. Install the matching Windows native runtime files beside the application.",
                error);
        }
    }
}
