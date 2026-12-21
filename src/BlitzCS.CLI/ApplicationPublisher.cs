using System.Diagnostics;
using System.Xml.Linq;
using System.Reflection.PortableExecutable;

namespace BlitzCS.CLI;

/// <summary>Packages Roslyn output as a self-contained application, with <see cref="DirectPublisher"/> or the .NET SDK.</summary>
internal static class ApplicationPublisher
{
    internal static void Build(string generated, string destination, string name,
        string target, ExternalCatalogResult catalog, IEnumerable<string> inputs, TextWriter output,
        TextWriter error, string? assets, bool graphical) =>
        Build(generated, destination, name, TargetCapabilities.ParseTarget(target), catalog, inputs, output, error, assets, graphical);

    internal static void Build(string generated, string destination, string name,
        CompilationTarget target, ExternalCatalogResult catalog, IEnumerable<string> inputs, TextWriter output,
        TextWriter error, string? assets, bool graphical, bool singleFile = false)
    {
        var windows = target.IsWindows();
        if (singleFile && !windows)
            throw new ArgumentException("--single-file is supported for Windows application packages.");
        var useRuntimeDirectory = windows && !singleFile;
        const string runtimeDirectory = "runtime";
        var externalFiles = catalog.Functions.ReferencePaths.Concat(catalog.NativeLibraries).Distinct().ToArray();
        if (windows && externalFiles.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new ArgumentException("Windows dependencies must have distinct filenames regardless of case.");
        foreach (var native in catalog.NativeLibraries.Except(catalog.BinaryLibraries ?? []))
        {
            TargetCapabilities.ValidateNativeLibrary(native, target);
        }
        var destinationPath = DotNetEmitter.CanonicalPath(destination);
        const string ownershipFile = ".blitzcs-package";
        const string ownershipStamp = "BlitzCS application package v1\n";
        var existingRuntime = new DirectoryInfo(Path.Combine(destinationPath, runtimeDirectory));
        bool HasOwnershipMarker(string directory)
        {
            var marker = Path.Combine(directory, ownershipFile);
            return File.Exists(marker) && File.ReadAllText(marker) == ownershipStamp;
        }

        if (File.Exists(destinationPath)) throw new ArgumentException("Package destination must be a directory.");
        var replacing = Directory.Exists(destinationPath);
        if (replacing && (new DirectoryInfo(destinationPath).LinkTarget is not null ||
            (!HasOwnershipMarker(destinationPath) &&
             !(existingRuntime.Exists && existingRuntime.LinkTarget is null && HasOwnershipMarker(existingRuntime.FullName)))))
            throw new ArgumentException($"Package destination '{destinationPath}' already exists and is not a BlitzCS package.");
        foreach (var input in inputs.Concat(catalog.Functions.ReferencePaths).Concat(catalog.NativeLibraries))
            if (DotNetEmitter.CanonicalPath(input).StartsWith(destinationPath + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new ArgumentException("Package destination contains a compiler input.");
        if (assets is not null)
        {
            var assetRoot = DotNetEmitter.CanonicalPath(assets).TrimEnd(Path.DirectorySeparatorChar);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (assetRoot.Equals(destinationPath, comparison) ||
                assetRoot.StartsWith(destinationPath + Path.DirectorySeparatorChar, comparison) ||
                destinationPath.StartsWith(assetRoot + Path.DirectorySeparatorChar, comparison))
                throw new ArgumentException("Asset directory and package destination must not overlap.");
        }
        // Publishing into a temporary directory keeps restore/compiler failures away from existing outputs.
        var workspace = Path.Combine(Path.GetTempPath(), "blitzcs-publish-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            var stage = Path.Combine(workspace, "input");
            var assemblyPath = Path.Combine(stage, name + ".dll");
            var binaries = BinaryTranslationStep.Prepare(catalog, assemblyPath, error, target.CanonicalName(), isPackageBuild: true);
            binaries.ValidateInputs(inputs.Concat(catalog.Functions.ReferencePaths).Concat(catalog.NativeLibraries));
            var applicationDirectory = windows
                ? "System.IO.Path.GetDirectoryName(System.Environment.ProcessPath) ?? System.AppContext.BaseDirectory"
                : "System.AppContext.BaseDirectory";
            var startup = $$"""
                internal static class BlitzStartup
                {
                    [System.Runtime.CompilerServices.ModuleInitializer]
                    internal static void Initialize()
                    {
                        var d = System.Environment.GetEnvironmentVariable("BLITZCS_WORKING_DIRECTORY");
                        System.Environment.SetEnvironmentVariable("BLITZCS_WORKING_DIRECTORY", null);
                        System.IO.Directory.SetCurrentDirectory(d is { Length: > 0 } && System.IO.Path.IsPathRooted(d) && System.IO.Directory.Exists(d) ? d : {{applicationDirectory}});
                    }
                }
                """;
            DotNetEmitter.Emit(generated + Environment.NewLine + startup, assemblyPath, "BlitzProgram", catalog.Functions.ReferencePaths,
                catalog.NativeLibraries, inputs, Microsoft.CodeAnalysis.OptimizationLevel.Release, embedSymbols: singleFile);
            binaries.Publish(output);
            var package = Path.Combine(workspace, "package");
            var publishedRuntime = useRuntimeDirectory ? Path.Combine(package, runtimeDirectory) : package;
            // Translated guests also read non-PE payloads by file path.
            var bundleAllContent = singleFile &&
                (catalog.BinaryLibraries is { Count: > 0 } || Directory.EnumerateFiles(stage, "*.bcx").Any());
            var toolchain = windows ? DirectPublisher.Select(target) : null;
            if (toolchain is not null)
                DirectPublisher.Publish(toolchain, stage, assemblyPath, name, package, useRuntimeDirectory ? runtimeDirectory : null,
                    singleFile, graphical, bundleAllContent, target, workspace, error);
            else
                PublishWithSdk(stage, assemblyPath, name, target, workspace, package, publishedRuntime, runtimeDirectory,
                    useRuntimeDirectory, singleFile, windows, graphical, bundleAllContent, error);
            if (assets is not null)
            {
                var packagedNames = new HashSet<string>(Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(package, path)), windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                packagedNames.Add(ownershipFile);
                var root = Path.GetFullPath(assets);
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Asset directory '{root}' does not exist.");
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(root, file);
                    if (useRuntimeDirectory && (relativePath.Equals(runtimeDirectory, StringComparison.OrdinalIgnoreCase) ||
                                    relativePath.StartsWith(runtimeDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException($"Asset '{relativePath}' conflicts with the published runtime directory.");
                    var assetTarget = Path.Combine(package, relativePath);
                    if (!packagedNames.Add(relativePath)) throw new ArgumentException($"Asset '{relativePath}' conflicts with a published dependency.");
                    Directory.CreateDirectory(Path.GetDirectoryName(assetTarget)!);
                    File.Copy(file, assetTarget);
                }
            }
            File.WriteAllText(Path.Combine(publishedRuntime, ownershipFile), ownershipStamp);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            var stagedDestination = destinationPath + ".blitzcs-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(stagedDestination);
                foreach (var file in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
                {
                    var copied = Path.Combine(stagedDestination, Path.GetRelativePath(package, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
                    File.Copy(file, copied);
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(copied, File.GetUnixFileMode(file));
                }
                var backup = destinationPath + ".previous-" + Guid.NewGuid().ToString("N");
                if (replacing) Directory.Move(destinationPath, backup);
                try { Directory.Move(stagedDestination, destinationPath); }
                catch
                {
                    if (replacing) Directory.Move(backup, destinationPath);
                    throw;
                }
                if (replacing) Directory.Delete(backup, true);
            }
            finally { if (Directory.Exists(stagedDestination)) Directory.Delete(stagedDestination, true); }
            output.WriteLine(Path.Combine(destinationPath, name + (windows ? ".exe" : "")));
        }
        finally { Directory.Delete(workspace, recursive: true); }
    }

    /// <summary>Publishes through <c>dotnet publish</c> of a generated shell project; needs the .NET SDK.</summary>
    private static void PublishWithSdk(string stage, string assemblyPath, string name, CompilationTarget target, string workspace,
        string package, string publishedRuntime, string runtimeDirectory, bool useRuntimeDirectory, bool singleFile, bool windows,
        bool graphical, bool bundleAllContent, TextWriter error)
    {
        // Publish a shell to obtain the SDK's apphost, runtimeconfig and dependency graph.
        // Keep the original Roslyn assembly: generated binding assemblies can reference runtime
        // implementation types, which cannot be recompiled against SDK reference-pack facades.
        File.WriteAllText(Path.Combine(stage, "PublishEntry.cs"),
            "internal static class BlitzProgram { public static void Main() {} }");
        var properties = CreatePropertyGroup(name, graphical);
        var items = new XElement("ItemGroup",
            new XElement("Compile", new XAttribute("Include", "PublishEntry.cs")));
        foreach (var file in Directory.EnumerateFiles(stage))
        {
            if (file == assemblyPath || file.EndsWith(".cs", StringComparison.Ordinal) ||
                file == Path.ChangeExtension(assemblyPath, ".runtimeconfig.json") ||
                file == Path.ChangeExtension(assemblyPath, ".pdb")) continue;
            // Managed reference closure was already discovered by the emitter. Native DLLs are content.
            var managed = false;
            if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                try { _ = System.Reflection.AssemblyName.GetAssemblyName(file); managed = true; }
                catch (BadImageFormatException) { }
            }
            items.Add(managed
                ? new XElement("Reference", new XAttribute("Include", Path.GetFileNameWithoutExtension(file)),
                    new XElement("HintPath", file), new XElement("Private", "true"))
                : new XElement("Content", new XAttribute("Include", file),
                    new XElement("CopyToPublishDirectory", "Always")));
        }
        var projectPath = Path.Combine(stage, "Application.csproj");
        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), properties, items);
        if (singleFile)
        {
            properties.SetElementValue("PublishSingleFile", "true");
            properties.Add(new XElement("IncludeNativeLibrariesForSelfExtract", "true"),
                new XElement("CopyOutputSymbolsToPublishDirectory", "false"),
                new XElement("PublishReadyToRunComposite", "false"));
            if (bundleAllContent)
                properties.Add(new XElement("IncludeAllContentForSelfExtract", "true"));
            // Supply the actual BASIC assembly before ReadyToRun and bundling.
            project.Add(new XElement("Target",
                new XAttribute("Name", "UseBlitzProgramAssembly"),
                new XAttribute("BeforeTargets", "ComputeResolvedFilesToPublishList"),
                new XElement("Copy", new XAttribute("SourceFiles", assemblyPath),
                    new XAttribute("DestinationFiles", "@(IntermediateAssembly)"))));
        }
        else if (windows)
        {
            // The SDK's default host points to a sibling DLL. Generate the public host
            // with explicit relative paths to the app and its private .NET runtime.
            project.Add(new XElement("Target",
                new XAttribute("Name", "CreateBlitzPackageAppHost"),
                new XAttribute("AfterTargets", "Publish"),
                new XElement("CreateAppHost",
                    new XAttribute("AppHostSourcePath", "$(AppHostSourcePath)"),
                    new XAttribute("AppHostDestinationPath", Path.Combine(package, name + ".exe")),
                    new XAttribute("AppBinaryName", runtimeDirectory + "/" + name + ".dll"),
                    new XAttribute("IntermediateAssembly", "@(IntermediateAssembly->'%(FullPath)')"),
                    new XAttribute("WindowsGraphicalUserInterface", graphical ? "true" : "false"))));
        }
        new XDocument(project).Save(projectPath);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = workspace,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        // Avoid mixing MSBuild/HostModel assemblies when invoked from dotnet test or a multi-SDK host.
        foreach (var variable in new[]
                 {
                     "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath", "MSBuildUserExtensionsPath",
                     "MSBuildLoadMicrosoftTargetsReadOnly", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
                     "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER"
                 })
            start.Environment.Remove(variable);
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var arg in new[] { "publish", projectPath, "-c", "Release", "-r",
                     target.RuntimeIdentifier(), "--self-contained", "true", "-o", publishedRuntime, "--nologo", "-nr:false" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the .NET SDK publisher.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(300_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new InvalidOperationException(".NET SDK publishing exceeded five minutes.");
        }
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($".NET SDK publishing failed ({process.ExitCode}). Install the .NET 10 SDK and restore access to the target runtime packs.{Environment.NewLine}{stdout.Result}{stderr.Result}");
        if (!singleFile)
        {
            File.Copy(assemblyPath, Path.Combine(publishedRuntime, name + ".dll"), overwrite: true);
            File.Copy(Path.ChangeExtension(assemblyPath, ".pdb"), Path.Combine(publishedRuntime, name + ".pdb"), overwrite: true);
        }
        if (useRuntimeDirectory)
        {
            File.Delete(Path.Combine(publishedRuntime, name + ".exe"));
            PrecompileAssembly(Path.Combine(publishedRuntime, name + ".dll"), publishedRuntime, workspace, target, error);
        }
    }

    /// <summary>
    /// Compiles a managed assembly ahead of time (ReadyToRun) so the game's very large methods are not
    /// JIT-compiled at tier 0 on first call. The SDK publish only precompiles the shell, because the original
    /// Roslyn assembly is copied over it. <paramref name="crossgen2"/> defaults to the crossgen2 pack in the
    /// local NuGet cache; without one the assembly stays IL-only, and so it does when crossgen2 fails.
    /// </summary>
    /// <param name="package">Directory whose assemblies are the references (the framework and the application).</param>
    internal static void PrecompileAssembly(string assembly, string package, string workspace, CompilationTarget target,
        TextWriter error, string? crossgen2 = null)
    {
        var fileName = Path.GetFileName(assembly);
        try
        {
            var tool = crossgen2 ?? FindCachedCrossgen2();
            if (tool is null) return; // Offline cache without the pack: keep the IL-only assembly.
            var output = Path.Combine(workspace, "r2r-" + fileName);
            var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in new[] { assembly, "-o", output, "-r", Path.Combine(package, "*.dll"),
                         "--targetos", "windows", "--targetarch", target.Is64Bit() ? "x64" : "x86", "-O" })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(300_000)) { process.Kill(entireProcessTree: true); process.WaitForExit(); File.Delete(output); error.WriteLine($"warning: crossgen2 timed out; {fileName} stays IL-only."); return; }
            Task.WaitAll(stdout, stderr);
            if (process.ExitCode != 0 || !File.Exists(output)) { error.WriteLine($"warning: crossgen2 failed; {fileName} stays IL-only."); return; }
            File.Move(output, assembly, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            error.WriteLine($"warning: could not precompile {fileName}: " + exception.Message);
        }
    }

    private static string? FindCachedCrossgen2()
    {
        var host = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var packs = Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            $"microsoft.netcore.app.crossgen2.{os}-{host}");
        if (!Directory.Exists(packs)) return null;
        return Directory.EnumerateDirectories(packs).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(dir => Path.Combine(dir, "tools", OperatingSystem.IsWindows() ? "crossgen2.exe" : "crossgen2"))
            .FirstOrDefault(File.Exists);
    }

    internal static XElement CreatePropertyGroup(string name, bool graphical) =>
        new("PropertyGroup",
            new XElement("TargetFramework", "net10.0"),
            new XElement("LangVersion", "14.0"),
            new XElement("OutputType", graphical ? "WinExe" : "Exe"),
            new XElement("AssemblyName", name),
            new XElement("StartupObject", "BlitzProgram"),
            new XElement("EnableDefaultItems", "false"),
            new XElement("GenerateAssemblyInfo", "false"),
            new XElement("UseAppHost", "true"),
            new XElement("SelfContained", "true"),
            new XElement("PublishTrimmed", "false"),
            new XElement("PublishSingleFile", "false"),
            new XElement("PublishReadyToRun", "true"),
            new XElement("TieredPGO", "true"),
            new XElement("InvariantGlobalization", "true"),
            new XElement("ConcurrentGarbageCollection", "true"),
            new XElement("ServerGarbageCollection", "false"));
}
