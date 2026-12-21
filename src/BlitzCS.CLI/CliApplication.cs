using System.Reflection;
using BlitzCS.BinaryCompiler;
using BlitzCS.Compiler;

namespace BlitzCS.CLI;

public static class CliApplication
{
    internal static string GetProductVersion()
    {
        var assembly = typeof(CliApplication).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+');
            return plusIndex >= 0 ? informational[..plusIndex] : informational;
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 1 && args[0] == "--version")
        {
            output.WriteLine(GetProductVersion());
            return 0;
        }

        if (args.Length >= 1 && args[0] == "run")
            return RunCommand(args[1..], output, error);

        string? target = null;
        var targetAt = Array.IndexOf(args, "--target");
        if (targetAt >= 0)
        {
            if (targetAt + 1 >= args.Length || !TargetCapabilities.TryParseTarget(args[targetAt + 1], out _))
            {
                error.WriteLine("--target expects linux-x64 or windows-x64 (or Win32, Linux32, Win64, Linux64).");
                return 2;
            }
            target = args[targetAt + 1];
            args = [.. args[..targetAt], .. args[(targetAt + 2)..]];
        }
        var externalPaths = new List<string>();
        string? tracePath = null;
        var remaining = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] is "--externals" or "--trace-resolution")
            {
                var option = args[index];
                if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                { error.WriteLine(option + " expects a path."); return 2; }
                if (option == "--externals") externalPaths.Add(args[index]);
                else if (tracePath is null) tracePath = args[index];
                else { error.WriteLine("--trace-resolution may only be supplied once."); return 2; }
            }
            else remaining.Add(args[index]);
        }
        args = remaining.ToArray();
        string? packageOutput = null;
        string? assets = null;
        var graphical = args.Contains("--gui");
        // Windows packages are one self-contained EXE unless --folder asks for the runtime/ directory layout.
        var singleFileRequested = args.Contains("--single-file");
        var folderRequested = args.Contains("--folder");
        args = args.Where(arg => arg is not ("--gui" or "--single-file" or "--folder")).ToArray();
        var assetsAt = Array.IndexOf(args, "--assets");
        if (assetsAt >= 0)
        {
            if (assetsAt + 1 >= args.Length) { error.WriteLine("--assets expects a directory."); return 2; }
            assets = args[assetsAt + 1];
            args = [.. args[..assetsAt], .. args[(assetsAt + 2)..]];
        }
        // Keep explicit DLL emission for existing tooling and compiler regression tests.
        var outputAt = Array.IndexOf(args, "-o");
        if (outputAt >= 0 && outputAt + 1 < args.Length && !args[outputAt + 1].EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            packageOutput = args[outputAt + 1];
            args = [.. args[..outputAt], .. args[(outputAt + 2)..]];
        }
        var packageBuild = args.Length == 2 && args[0] == "build";
        var syntaxOnly = args.Length == 2 && args[0] == "check-syntax";
        var semanticsOnly = args.Length == 2 && args[0] == "check-semantics";
        var dependencyAudit = args.Length == 2 && args[0] == "audit-dependencies";
        if (syntaxOnly && (externalPaths.Count > 0 || tracePath is not null) || !packageBuild && !syntaxOnly && !semanticsOnly && !dependencyAudit && (args.Length != 4 || args[0] != "build" || args[2] != "-o"))
        {
            PrintUsage(error);
            return 2;
        }

        try
        {
            var sourcePath = Path.GetFullPath(args[1]);
            if (!string.Equals(Path.GetExtension(sourcePath), ".bb", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Source must have the .bb extension.");
            if (singleFileRequested && folderRequested)
                throw new ArgumentException("--single-file and --folder select different package layouts; use one.");
            if ((singleFileRequested || folderRequested) && !packageBuild)
                throw new ArgumentException($"{(folderRequested ? "--folder" : "--single-file")} requires an application package build.");
            if (syntaxOnly)
            {
                BasicCompiler.ValidateSyntax(BasicCompiler.ReadSourceFile(sourcePath), sourcePath);
                output.WriteLine("Syntax validated; semantics, external binding and assembly emission were not checked.");
                return 0;
            }
            var programDirectory = Path.GetDirectoryName(sourcePath)!;
            var excludedDecls = ExternalCatalog.CollectReferencedDeclsPaths(externalPaths);
            var autoDecls = UserLibResolver.DiscoverDeclsFiles(sourcePath, excludedDecls);
            target = UserLibResolver.InspectUserLibTarget(autoDecls, programDirectory, target, dependencyAudit ? error : output);

            // Look only beside this CLI installation. Explicit catalogs always win.
            if (externalPaths.Count == 0 && (packageBuild || semanticsOnly || dependencyAudit)
                && RuntimeCatalogSelector.FindBundled(AppContext.BaseDirectory, target) is { } bundled)
                externalPaths.Add(bundled);
            if (semanticsOnly || dependencyAudit)
            {
                using var semanticCatalog = externalPaths.Count > 0 || autoDecls.Count > 0
                    ? ExternalCatalog.LoadMany(externalPaths, target, autoUserLibDecls: autoDecls, programDirectory: programDirectory)
                    : new ExternalCatalogResult(ExternalFunctionRegistry.Empty, []);
                if (dependencyAudit || tracePath is not null)
                {
                    var report = DependencyResolutionReport.Create(BasicCompiler.ReadSourceFile(sourcePath),sourcePath,semanticCatalog,tracePath,assets);
                    if (dependencyAudit) { output.WriteLine(report.Json); return report.Unresolved == 0 ? 0 : 1; }
                }
                var unbound = BasicCompiler.CheckSemantics(BasicCompiler.ReadSourceFile(sourcePath), sourcePath, semanticCatalog.Functions);
                foreach (var call in unbound)
                    output.WriteLine($"{call.SourcePath}({call.Line},{call.Column}): {call.MissingImplementationMessage}");
                output.WriteLine($"Semantic validation succeeded; {unbound.Count} external call(s) lack implementations.");
                return 0;
            }
            if (packageBuild)
            {
                // Application and translated native code must always agree about the runtime target.
                var applicationTarget = target is null ? CompilationTarget.Win64 : TargetCapabilities.ParseTarget(target);
                // Linux packages have no single-file layout; asking for one explicitly is still an error.
                var singleFile = singleFileRequested || !folderRequested && applicationTarget.IsWindows();
                using var packageCatalog = externalPaths.Count > 0 || autoDecls.Count > 0
                    ? ExternalCatalog.LoadMany(externalPaths, target, isPackageBuild: true, autoUserLibDecls: autoDecls, programDirectory: programDirectory)
                    : new ExternalCatalogResult(ExternalFunctionRegistry.Empty, []);
                if (tracePath is not null) _ = DependencyResolutionReport.Create(BasicCompiler.ReadSourceFile(sourcePath),sourcePath,packageCatalog,tracePath,assets);
                var code = BasicCompiler.Compile(BasicCompiler.ReadSourceFile(sourcePath), sourcePath, packageCatalog.Functions, out var inputs);
                var name = Path.GetFileNameWithoutExtension(sourcePath);
                var destination = packageOutput ?? Path.Combine("dist", name);
                if (destination.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    name = Path.GetFileNameWithoutExtension(destination);
                    destination = Path.Combine(Path.GetDirectoryName(destination) ?? ".", name);
                }
                ApplicationPublisher.Build(code, destination, name, applicationTarget, packageCatalog,
                    inputs.Concat(packageCatalog.InputPaths ?? []), output, error, assets, graphical, singleFile);
                return 0;
            }
            if (packageOutput is not null || assets is not null || graphical)
                throw new ArgumentException("--assets and --gui require an application package build.");
            var outputPath = Path.GetFullPath(args[3]);
            using var catalog = externalPaths.Count > 0 || autoDecls.Count > 0
                ? ExternalCatalog.LoadMany(externalPaths, target, isPackageBuild: false, autoUserLibDecls: autoDecls, programDirectory: programDirectory)
                : new ExternalCatalogResult(ExternalFunctionRegistry.Empty, []);
            if (tracePath is not null) _ = DependencyResolutionReport.Create(BasicCompiler.ReadSourceFile(sourcePath),sourcePath,catalog,tracePath);
            if (target is not null)
            {
                var explicitTarget = TargetCapabilities.ParseTarget(target);
                foreach (var native in catalog.NativeLibraries.Except(catalog.BinaryLibraries ?? []))
                    TargetCapabilities.ValidateNativeLibrary(native, explicitTarget);
            }
            // Binary binding diagnostics precede BASIC semantic diagnostics; output paths are validated once
            // the compiler has reported its source inputs and before anything is written.
            var binaries = BinaryTranslationStep.Prepare(catalog, outputPath, error, target);
            var generated = BasicCompiler.Compile(BasicCompiler.ReadSourceFile(sourcePath), sourcePath, catalog.Functions, out var sourceInputs);
            binaries.ValidateInputs(sourceInputs.Concat(catalog.InputPaths ?? [])
                .Concat(catalog.Functions.ReferencePaths).Concat(catalog.NativeLibraries));
            DotNetEmitter.Emit(generated, outputPath, entryPointTypeName: "BlitzProgram",
                referencePaths: catalog.Functions.ReferencePaths, nativeLibraryPaths: catalog.NativeLibraries,
                inputPaths: sourceInputs.Concat(catalog.InputPaths ?? []));
            binaries.Publish(output);
            output.WriteLine(outputPath);
            return 0;
        }
        catch (Exception exception) when (exception is BasicDiagnosticException
            or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or System.Text.Json.JsonException or KeyNotFoundException or TypeLoadException or BadImageFormatException
            or System.Reflection.AmbiguousMatchException or PeRebaseException or System.ComponentModel.Win32Exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int RunCommand(string[] args, TextWriter output, TextWriter error)
    {
        var separator = Array.IndexOf(args, "--");
        var cliArgs = separator >= 0 ? args[..separator] : args;
        var programArgs = separator >= 0 ? args[(separator + 1)..] : [];
        string? inputPath = null;
        string? target = null;
        var externalPaths = new List<string>();
        var trailingArgs = new List<string>();

        for (var i = 0; i < cliArgs.Length; i++)
        {
            if (inputPath is not null && inputPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                trailingArgs.AddRange(cliArgs[i..]);
                break;
            }
            if (cliArgs[i] is "--target" or "--externals")
            {
                var option = cliArgs[i];
                if (++i >= cliArgs.Length || cliArgs[i].StartsWith("--", StringComparison.Ordinal))
                {
                    error.WriteLine(option + " expects a value.");
                    return 2;
                }
                if (option == "--target")
                {
                    if (!TargetCapabilities.TryParseTarget(cliArgs[i], out _))
                    {
                        error.WriteLine("--target expects linux-x64 or windows-x64 (or Win32, Linux32, Win64, Linux64).");
                        return 2;
                    }
                    target = cliArgs[i];
                }
                else
                {
                    externalPaths.Add(cliArgs[i]);
                }
            }
            else if (cliArgs[i].StartsWith("--", StringComparison.Ordinal) || inputPath is not null)
            {
                PrintUsage(error);
                return 2;
            }
            else
            {
                inputPath = cliArgs[i];
            }
        }

        if (inputPath is null)
        {
            PrintUsage(error);
            return 2;
        }

        var combinedArgs = trailingArgs.Count > 0 ? [.. trailingArgs, .. programArgs] : programArgs;
        try
        {
            var fullPath = Path.GetFullPath(inputPath);
            if (fullPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                if (target is not null || externalPaths.Count > 0)
                {
                    PrintUsage(error);
                    return 2;
                }
                return InMemoryProgramRunner.RunAssembly(fullPath, combinedArgs, error);
            }
            if (!fullPath.EndsWith(".bb", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Input must have the .bb or .dll extension.");

            var programDirectory = Path.GetDirectoryName(fullPath)!;
            var excludedDecls = ExternalCatalog.CollectReferencedDeclsPaths(externalPaths);
            var autoDecls = UserLibResolver.DiscoverDeclsFiles(fullPath, excludedDecls);
            target = UserLibResolver.InspectUserLibTarget(autoDecls, programDirectory, target, error);

            if (externalPaths.Count == 0 && RuntimeCatalogSelector.FindBundled(AppContext.BaseDirectory, target) is { } bundled)
                externalPaths.Add(bundled);

            if (target is not null && TargetCapabilities.ParseTarget(target) == CompilationTarget.Win32 && Environment.Is64BitProcess)
                return PackagedProgramRunner.Run(fullPath, externalPaths, CompilationTarget.Win32, combinedArgs, output, error);

            using var catalog = externalPaths.Count > 0 || autoDecls.Count > 0
                ? ExternalCatalog.LoadMany(externalPaths, target, isPackageBuild: false, autoUserLibDecls: autoDecls, programDirectory: programDirectory)
                : new ExternalCatalogResult(ExternalFunctionRegistry.Empty, []);
            if (target is not null)
            {
                var explicitTarget = TargetCapabilities.ParseTarget(target);
                foreach (var native in catalog.NativeLibraries.Except(catalog.BinaryLibraries ?? []))
                    TargetCapabilities.ValidateNativeLibrary(native, explicitTarget);
                if (explicitTarget == CompilationTarget.Linux32 && Environment.Is64BitProcess && catalog.NativeLibraries.Count > 0)
                    throw new InvalidOperationException("Cannot execute a 32-bit native userlib in-memory inside the 64-bit CLI host; run 'blitzcs build <source.bb>' to build a 32-bit package.");
            }
            return InMemoryProgramRunner.RunSource(fullPath, catalog, combinedArgs, error);
        }
        catch (Exception exception) when (exception is BasicDiagnosticException
            or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or System.Text.Json.JsonException or KeyNotFoundException or TypeLoadException or BadImageFormatException
            or System.Reflection.AmbiguousMatchException or PeRebaseException or System.ComponentModel.Win32Exception)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void PrintUsage(TextWriter error)
    {
        error.WriteLine("Usage: blitzcs build <source.bb> [-o <package-directory|output.dll>] [--externals <catalog-or-decls>]... [--trace-resolution <report.json>] [--target Win32|Win64|linux-x64|windows-x64] [--assets <directory>] [--gui] [--folder]");
        error.WriteLine("       blitzcs run <program.dll|source.bb> [--target Win32|Win64|linux-x64|windows-x64] [--externals <catalog-or-decls>]... [-- <args>...]");
        error.WriteLine("       blitzcs check-syntax <source.bb>");
        error.WriteLine("       blitzcs audit-dependencies <source.bb> [--target Win32|Win64|linux-x64|windows-x64] [--externals <catalog-or-decls>]... [--trace-resolution <report.json>]");
        error.WriteLine("       blitzcs check-semantics <source.bb> [--target Win32|Win64|linux-x64|windows-x64] [--externals <catalog-or-decls>]... [--trace-resolution <report.json>]");
        error.WriteLine("       blitzcs --version");
    }
}
