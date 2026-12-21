using System.Xml.Linq;

namespace BlitzCS.CLI;

/// <summary>One file of a .NET runtime pack, as its data/RuntimeList.xml describes it.</summary>
internal sealed record RuntimePackFile(string SourcePath, bool Managed, string? AssemblyVersion, string? FileVersion,
    bool DropFromSingleFile)
{
    public string FileName => Path.GetFileName(SourcePath);
}

/// <summary>
/// The .NET pieces a self-contained package is made of, found without the .NET SDK: a runtime pack
/// (framework files), a host pack (apphost and singlefilehost) and, optionally, crossgen2 for ReadyToRun.
/// </summary>
/// <remarks>
/// A toolchain directory holds the packs as NuGet extracts them, without the version folder:
/// <c>runtime.&lt;rid&gt;</c>, <c>host.&lt;rid&gt;</c> and <c>crossgen2.&lt;host-rid&gt;</c>. It is looked for in
/// <c>BLITZCS_TOOLCHAIN</c>, then in <c>toolchain</c> beside the compiler. On a development machine the
/// NuGet cache and the .NET installation's packs folder are used instead.
/// </remarks>
internal sealed class RuntimeToolchain
{
    private RuntimeToolchain(string runtimeIdentifier, string version, string runtimePack, string hostDirectory, string? crossgen2)
    {
        RuntimeIdentifier = runtimeIdentifier;
        Version = version;
        RuntimePack = runtimePack;
        HostDirectory = hostDirectory;
        Crossgen2 = crossgen2;
        Files = ReadRuntimeList(runtimePack, runtimeIdentifier);
    }

    public string RuntimeIdentifier { get; }
    /// <summary>The runtime pack version, for example 10.0.16.</summary>
    public string Version { get; }
    public string RuntimePack { get; }
    public string HostDirectory { get; }
    public string? Crossgen2 { get; }
    public IReadOnlyList<RuntimePackFile> Files { get; }
    public string AppHost => Path.Combine(HostDirectory, HostFileName("apphost"));
    public string SingleFileHost => Path.Combine(HostDirectory, HostFileName("singlefilehost"));

    private string HostFileName(string name) => RuntimeIdentifier.StartsWith("win-", StringComparison.Ordinal) ? name + ".exe" : name;

    /// <summary>Finds a complete toolchain for <paramref name="runtimeIdentifier"/>, or returns null.</summary>
    public static RuntimeToolchain? Locate(string runtimeIdentifier) =>
        Locate(runtimeIdentifier,
            [Environment.GetEnvironmentVariable("BLITZCS_TOOLCHAIN"), Path.Combine(AppContext.BaseDirectory, "toolchain")],
            Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            DotNetRoot(), Environment.Version.ToString(3));

    /// <param name="toolchainRoots">Toolchain directories, searched first and in order.</param>
    /// <param name="nuget">The NuGet packages folder.</param>
    /// <param name="dotnet">The .NET installation, whose packs folder may hold the host pack.</param>
    /// <param name="preferred">The runtime version to prefer, normally the one the compiler runs on.</param>
    internal static RuntimeToolchain? Locate(string runtimeIdentifier, IEnumerable<string?> toolchainRoots, string nuget,
        string? dotnet, string preferred)
    {
        var hostRid = HostRuntimeIdentifier();
        foreach (var root in toolchainRoots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            var runtime = Path.Combine(root, "runtime." + runtimeIdentifier);
            var host = Path.Combine(root, "host." + runtimeIdentifier, "runtimes", runtimeIdentifier, "native");
            var crossgen = Path.Combine(root, "crossgen2." + hostRid, "tools", Crossgen2FileName());
            if (IsRuntimePack(runtime) && Directory.Exists(host))
                return new RuntimeToolchain(runtimeIdentifier, ReadPackVersion(runtime) ?? preferred, runtime, host,
                    File.Exists(crossgen) ? crossgen : null);
        }

        var runtimeVersions = VersionDirectories(Path.Combine(nuget, "microsoft.netcore.app.runtime." + runtimeIdentifier))
            .Where(IsRuntimePack).ToArray();
        var hostVersions = VersionDirectories(Path.Combine(nuget, "microsoft.netcore.app.host." + runtimeIdentifier))
            .Concat(dotnet is not null
                ? VersionDirectories(Path.Combine(dotnet, "packs", "Microsoft.NETCore.App.Host." + runtimeIdentifier))
                : [])
            .Select(directory => Path.Combine(directory, "runtimes", runtimeIdentifier, "native"))
            .Where(Directory.Exists).ToArray();
        var selectedRuntime = Choose(runtimeVersions, preferred);
        if (selectedRuntime is null) return null;
        var version = Path.GetFileName(selectedRuntime);
        // The host must come from the same release as the runtime it starts.
        var selectedHost = hostVersions.FirstOrDefault(directory => VersionOf(directory) == version);
        if (selectedHost is null) return null;
        var crossgenTool = Choose(VersionDirectories(Path.Combine(nuget, "microsoft.netcore.app.crossgen2." + hostRid))
            .Where(directory => File.Exists(Path.Combine(directory, "tools", Crossgen2FileName()))).ToArray(), version);
        return new RuntimeToolchain(runtimeIdentifier, version, selectedRuntime, selectedHost,
            crossgenTool is null ? null : Path.Combine(crossgenTool, "tools", Crossgen2FileName()));
    }

    // <host>/runtimes/<rid>/native -> <version>
    private static string VersionOf(string hostNativeDirectory) =>
        Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(hostNativeDirectory)))!)!;

    private static string? Choose(IReadOnlyList<string> versionDirectories, string preferred)
    {
        var exact = versionDirectories.FirstOrDefault(directory => Path.GetFileName(directory) == preferred);
        if (exact is not null) return exact;
        var major = preferred.Split('.')[0] + ".";
        // Same major version only: generated code is compiled against this runtime's assemblies.
        return versionDirectories
            .Where(directory => Path.GetFileName(directory).StartsWith(major, StringComparison.Ordinal) &&
                                System.Version.TryParse(Path.GetFileName(directory), out _))
            .OrderByDescending(directory => System.Version.Parse(Path.GetFileName(directory)))
            .FirstOrDefault();
    }

    private static IEnumerable<string> VersionDirectories(string packageDirectory) =>
        Directory.Exists(packageDirectory) ? Directory.EnumerateDirectories(packageDirectory) : [];

    private static bool IsRuntimePack(string directory) => File.Exists(Path.Combine(directory, "data", "RuntimeList.xml"));

    private static string? ReadPackVersion(string runtimePack)
    {
        var versions = Path.Combine(runtimePack, "Microsoft.NETCore.App.versions.txt");
        // Line 1 is the source commit, line 2 the version.
        return File.Exists(versions) ? File.ReadLines(versions).Skip(1).FirstOrDefault()?.Trim() : null;
    }

    private static string? DotNetRoot()
    {
        var configured = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(configured) && Directory.Exists(configured)) return configured;
        // <root>/shared/Microsoft.NETCore.App/<version>/ when the compiler runs on an installed runtime.
        var runtimeDirectory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(runtimeDirectory)));
        return root is not null && Directory.Exists(Path.Combine(root, "packs")) ? root : null;
    }

    private static string HostRuntimeIdentifier()
    {
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        return os + "-" + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
    }

    private static string Crossgen2FileName() => OperatingSystem.IsWindows() ? "crossgen2.exe" : "crossgen2";

    private static IReadOnlyList<RuntimePackFile> ReadRuntimeList(string runtimePack, string runtimeIdentifier)
    {
        var list = XDocument.Load(Path.Combine(runtimePack, "data", "RuntimeList.xml"));
        var files = new List<RuntimePackFile>();
        foreach (var file in list.Root!.Elements("File"))
        {
            var relative = (string?)file.Attribute("Path") ?? throw new InvalidDataException("RuntimeList.xml entry without a path.");
            var type = (string?)file.Attribute("Type");
            if (type is not ("Managed" or "Native")) continue; // Resources and PGO data are not part of a package.
            var source = Path.Combine(runtimePack, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(source)) throw new FileNotFoundException($"Runtime pack file '{relative}' is missing.", source);
            files.Add(new RuntimePackFile(source, type == "Managed", (string?)file.Attribute("AssemblyVersion"),
                (string?)file.Attribute("FileVersion"), (string?)file.Attribute("DropFromSingleFile") == "true"));
        }
        if (files.GroupBy(file => file.FileName, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new InvalidDataException($"Runtime pack for {runtimeIdentifier} has two files with the same name.");
        return files;
    }
}
