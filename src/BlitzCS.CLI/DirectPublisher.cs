using System.Runtime.InteropServices;
using System.Text.Json;
#if BLITZCS_HAS_HOSTMODEL
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.NET.HostModel.AppHost;
using Microsoft.NET.HostModel.Bundle;
#endif

namespace BlitzCS.CLI;

/// <summary>
/// Lays out a self-contained Windows package from a runtime pack, a host pack and crossgen2, doing what
/// <c>dotnet publish</c> does for BlitzCS packages without needing the .NET SDK or MSBuild.
/// </summary>
internal static class DirectPublisher
{
    /// <summary>Environment variable that picks the publisher: <c>sdk</c>, <c>direct</c>, or unset for direct when a toolchain is found.</summary>
    internal const string PublisherVariable = "BLITZCS_PUBLISHER";

    /// <summary>Returns the toolchain to publish with, or null to use the .NET SDK.</summary>
    internal static RuntimeToolchain? Select(CompilationTarget target)
    {
        var choice = Environment.GetEnvironmentVariable(PublisherVariable);
        if (string.Equals(choice, "sdk", StringComparison.OrdinalIgnoreCase) || !target.IsWindows()) return null;
#if !BLITZCS_HAS_HOSTMODEL
        if (string.Equals(choice, "direct", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{PublisherVariable}=direct is not supported in this build because Microsoft.NET.HostModel was not available for {RuntimeInformation.ProcessArchitecture}.");
        return null;
#else
        var toolchain = RuntimeToolchain.Locate(target.RuntimeIdentifier());
        if (toolchain is null && string.Equals(choice, "direct", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{PublisherVariable}=direct, but no .NET runtime pack and host pack for {target.RuntimeIdentifier()} were found.");
        return toolchain;
#endif
    }

    /// <param name="stage">The compiler's output: the game assembly, its managed references, native libraries and content.</param>
    /// <param name="package">The package root; the executable is written here.</param>
    /// <param name="runtimeDirectory">Where the runtime goes in the folder layout (inside <paramref name="package"/>); ignored for one file.</param>
    internal static void Publish(RuntimeToolchain toolchain, string stage, string assemblyPath, string name, string package,
        string? runtimeDirectory, bool singleFile, bool graphical, bool bundleAllContent, CompilationTarget target,
        string workspace, TextWriter error)
    {
#if !BLITZCS_HAS_HOSTMODEL
        throw new NotSupportedException($"DirectPublisher is not available in this {RuntimeInformation.ProcessArchitecture} CLI build.");
#else
        var files = singleFile ? Path.Combine(workspace, "bundle") : Path.Combine(package, runtimeDirectory!);
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(package);

        // Framework files. Natives the single-file host links statically are left out of one-file packages.
        var framework = toolchain.Files.Where(file => !(singleFile && file.DropFromSingleFile))
            .ToDictionary(file => file.FileName, StringComparer.OrdinalIgnoreCase);
        var applicationAssemblies = new List<string>();
        foreach (var file in Directory.EnumerateFiles(stage))
        {
            if (file == assemblyPath || file.EndsWith(".cs", StringComparison.Ordinal) ||
                file == Path.ChangeExtension(assemblyPath, ".runtimeconfig.json") ||
                file == Path.ChangeExtension(assemblyPath, ".deps.json") ||
                file == Path.ChangeExtension(assemblyPath, ".pdb")) continue;
            var fileName = Path.GetFileName(file);
            var managed = IsManagedAssembly(file);
            if (framework.TryGetValue(fileName, out var frameworkFile))
            {
                // Same rule as the SDK's conflict resolution: the higher assembly version, then file version, wins.
                if (!managed || !frameworkFile.Managed || !ApplicationWins(file, frameworkFile)) continue;
                framework.Remove(fileName);
            }
            File.Copy(file, Path.Combine(files, fileName));
            if (managed) applicationAssemblies.Add(Path.Combine(files, fileName));
        }
        foreach (var file in framework.Values) File.Copy(file.SourcePath, Path.Combine(files, file.FileName));
        var gameAssembly = Path.Combine(files, name + ".dll");
        File.Copy(assemblyPath, gameAssembly);
        if (!singleFile) File.Copy(Path.ChangeExtension(assemblyPath, ".pdb"), Path.Combine(files, name + ".pdb"));

        // ReadyToRun for the game and its managed references; framework assemblies already are.
        foreach (var assembly in applicationAssemblies.Append(gameAssembly))
            if (NeedsReadyToRun(assembly))
                ApplicationPublisher.PrecompileAssembly(assembly, files, workspace, target, error, toolchain.Crossgen2);

        WriteDependencies(Path.Combine(files, name + ".deps.json"), name, toolchain, framework.Values, applicationAssemblies);
        WriteRuntimeConfig(Path.Combine(files, name + ".runtimeconfig.json"), toolchain.Version);

        if (!singleFile)
        {
            HostWriter.CreateAppHost(toolchain.AppHost, Path.Combine(package, name + ".exe"),
                runtimeDirectory + "/" + name + ".dll", graphical, assemblyToCopyResourcesFrom: gameAssembly);
            return;
        }

        var host = Path.Combine(workspace, "host", name + ".exe");
        Directory.CreateDirectory(Path.GetDirectoryName(host)!);
        HostWriter.CreateAppHost(toolchain.SingleFileHost, host, name + ".dll", graphical, assemblyToCopyResourcesFrom: gameAssembly);
        var bundled = new List<FileSpec> { new(host, name + ".exe") };
        foreach (var file in Directory.EnumerateFiles(files))
        {
            var fileName = Path.GetFileName(file);
            // What the SDK leaves beside the executable: symbols, and content that is neither a PE file nor
            // the dependency/runtime configuration unless all content is bundled.
            var excluded = fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
                (!bundleAllContent && !IsPortableExecutable(file) &&
                 fileName != name + ".deps.json" && fileName != name + ".runtimeconfig.json");
            if (excluded) File.Copy(file, Path.Combine(package, fileName));
            else bundled.Add(new FileSpec(file, fileName));
        }
        var options = BundleOptions.BundleNativeBinaries | (bundleAllContent ? BundleOptions.BundleAllContent : BundleOptions.None);
        var architecture = target.Is64Bit() ? Architecture.X64 : Architecture.X86;
        new Bundler(name + ".exe", package, options, OSPlatform.Windows, architecture, new Version(10, 0))
            .GenerateBundle(bundled);
#endif
    }

#if BLITZCS_HAS_HOSTMODEL
    private static bool ApplicationWins(string file, RuntimePackFile frameworkFile)
    {
        var application = System.Reflection.AssemblyName.GetAssemblyName(file).Version ?? new Version();
        var frameworkVersion = Version.TryParse(frameworkFile.AssemblyVersion, out var parsed) ? parsed : new Version();
        if (application != frameworkVersion) return application > frameworkVersion;
        var applicationFile = Version.TryParse(System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileVersion, out var fileVersion) ? fileVersion : new Version();
        var frameworkFileVersion = Version.TryParse(frameworkFile.FileVersion, out var other) ? other : new Version();
        return applicationFile > frameworkFileVersion;
    }

    private static bool IsPortableExecutable(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var reader = new PEReader(stream);
            _ = reader.PEHeaders;
            return true;
        }
        catch (BadImageFormatException) { return false; }
    }
#endif

    internal static bool IsManagedAssembly(string file)
    {
        if (!file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        try { _ = System.Reflection.AssemblyName.GetAssemblyName(file); return true; }
        catch (BadImageFormatException) { return false; }
    }

#if BLITZCS_HAS_HOSTMODEL
    /// <summary>IL-only assemblies that are not ReadyToRun already and are not reference assemblies.</summary>
    private static bool NeedsReadyToRun(string assembly)
    {
        using var stream = File.OpenRead(assembly);
        using var reader = new PEReader(stream);
        var header = reader.PEHeaders.CorHeader;
        if (header is null || (header.Flags & CorFlags.ILOnly) == 0 || header.ManagedNativeHeaderDirectory.Size != 0) return false;
        var metadata = reader.GetMetadataReader();
        foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind == HandleKind.TypeReference &&
                metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)parent).Name) == "ReferenceAssemblyAttribute")
                return false;
        }
        return true;
    }

    /// <summary>Writes the dependency manifest in the shape the SDK gives self-contained applications.</summary>
    private static void WriteDependencies(string path, string name, RuntimeToolchain toolchain,
        IEnumerable<RuntimePackFile> framework, IReadOnlyList<string> applicationAssemblies)
    {
        var target = ".NETCoreApp,Version=v10.0/" + toolchain.RuntimeIdentifier;
        var runtimePack = "runtimepack.Microsoft.NETCore.App.Runtime." + toolchain.RuntimeIdentifier;
        var references = applicationAssemblies
            .Select(file => (File: file, Name: System.Reflection.AssemblyName.GetAssemblyName(file)))
            .OrderBy(reference => reference.Name.Name, StringComparer.Ordinal).ToArray();
        using var stream = File.Create(path);
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteStartObject("runtimeTarget");
        json.WriteString("name", target);
        json.WriteString("signature", "");
        json.WriteEndObject();
        json.WriteStartObject("compilationOptions");
        json.WriteEndObject();
        json.WriteStartObject("targets");
        json.WriteStartObject(".NETCoreApp,Version=v10.0");
        json.WriteEndObject();
        json.WriteStartObject(target);

        json.WriteStartObject(name + "/1.0.0");
        json.WriteStartObject("dependencies");
        foreach (var reference in references) json.WriteString(reference.Name.Name!, VersionText(reference.Name.Version));
        json.WriteString(runtimePack, toolchain.Version);
        json.WriteEndObject();
        json.WriteStartObject("runtime");
        json.WriteStartObject(name + ".dll");
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteEndObject();

        json.WriteStartObject(runtimePack + "/" + toolchain.Version);
        var managed = framework.Where(file => file.Managed).OrderBy(file => file.FileName, StringComparer.Ordinal).ToArray();
        var native = framework.Where(file => !file.Managed).OrderBy(file => file.FileName, StringComparer.Ordinal).ToArray();
        json.WriteStartObject("runtime");
        foreach (var file in managed)
        {
            json.WriteStartObject(file.FileName);
            if (file.AssemblyVersion is not null) json.WriteString("assemblyVersion", file.AssemblyVersion);
            if (file.FileVersion is not null) json.WriteString("fileVersion", file.FileVersion);
            json.WriteEndObject();
        }
        json.WriteEndObject();
        if (native.Length > 0)
        {
            json.WriteStartObject("native");
            foreach (var file in native)
            {
                json.WriteStartObject(file.FileName);
                if (file.FileVersion is not null) json.WriteString("fileVersion", file.FileVersion);
                json.WriteEndObject();
            }
            json.WriteEndObject();
        }
        json.WriteEndObject();

        foreach (var reference in references)
        {
            json.WriteStartObject(reference.Name.Name + "/" + VersionText(reference.Name.Version));
            json.WriteStartObject("runtime");
            json.WriteStartObject(Path.GetFileName(reference.File));
            json.WriteString("assemblyVersion", VersionText(reference.Name.Version));
            json.WriteString("fileVersion", FileVersion(reference.File));
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.WriteEndObject();

        json.WriteStartObject("libraries");
        WriteLibrary(json, name + "/1.0.0", "project");
        WriteLibrary(json, runtimePack + "/" + toolchain.Version, "runtimepack");
        foreach (var reference in references)
            WriteLibrary(json, reference.Name.Name + "/" + VersionText(reference.Name.Version), "reference");
        json.WriteEndObject();
        // The runtime identifier fallback graph the SDK writes for Windows targets.
        json.WriteStartObject("runtimes");
        json.WriteStartArray(toolchain.RuntimeIdentifier);
        foreach (var fallback in new[] { "win", "any", "base" }) json.WriteStringValue(fallback);
        json.WriteEndArray();
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static void WriteLibrary(Utf8JsonWriter json, string key, string type)
    {
        json.WriteStartObject(key);
        json.WriteString("type", type);
        json.WriteBoolean("serviceable", false);
        json.WriteString("sha512", "");
        json.WriteEndObject();
    }

    private static string VersionText(Version? version) => (version ?? new Version(0, 0, 0, 0)).ToString();

    private static string FileVersion(string file)
    {
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
        return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
    }
#endif

    /// <summary>The runtime options <see cref="ApplicationPublisher.CreatePropertyGroup"/> asks the SDK for.</summary>
    internal static void WriteRuntimeConfig(string path, string version)
    {
        using var stream = File.Create(path);
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteStartObject("runtimeOptions");
        json.WriteString("tfm", "net10.0");
        json.WriteStartArray("includedFrameworks");
        json.WriteStartObject();
        json.WriteString("name", "Microsoft.NETCore.App");
        json.WriteString("version", version);
        json.WriteEndObject();
        json.WriteEndArray();
        json.WriteStartObject("configProperties");
        json.WriteBoolean("System.GC.Concurrent", true);
        json.WriteBoolean("System.GC.Server", false);
        json.WriteBoolean("System.Globalization.Invariant", true);
        json.WriteBoolean("System.Globalization.PredefinedCulturesOnly", true);
        json.WriteBoolean("System.Reflection.Metadata.MetadataUpdater.IsSupported", false);
        json.WriteBoolean("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", false);
        json.WriteBoolean("System.Runtime.TieredPGO", true);
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteEndObject();
    }
}
