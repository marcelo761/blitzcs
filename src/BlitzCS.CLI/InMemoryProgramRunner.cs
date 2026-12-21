using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using BlitzCS.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace BlitzCS.CLI;

/// <summary>Executes emitted .NET assemblies and BASIC sources from memory bytes to avoid temp-file locks and Smart App Control blocks.</summary>
internal static class InMemoryProgramRunner
{
    private const string ProgramDirectoryKey = "BLITZCS_PROGRAM_DIRECTORY";

    internal static int RunAssembly(string assemblyPath, string[] programArgs, TextWriter error)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Assembly must have the .dll extension.");
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Assembly '{fullPath}' does not exist.", fullPath);

        var peBytes = File.ReadAllBytes(fullPath);
        var pdbPath = Path.ChangeExtension(fullPath, ".pdb");
        var pdbBytes = File.Exists(pdbPath) ? File.ReadAllBytes(pdbPath) : null;
        return ExecuteBytes(peBytes, pdbBytes, Path.GetDirectoryName(fullPath)!, fullPath, null, null, programArgs, error);
    }

    internal static int RunSource(string sourcePath, ExternalCatalogResult catalog, string[] programArgs, TextWriter error)
    {
        var fullPath = Path.GetFullPath(sourcePath);
        if (!string.Equals(Path.GetExtension(fullPath), ".bb", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Source must have the .bb extension.");
        if (catalog.BinaryLibraries is { Count: > 0 })
            throw new InvalidOperationException("In-memory 'blitzcs run' for .bb sources does not support binaryLibraries; run 'blitzcs build' followed by 'blitzcs run <output.dll>'.");

        var generated = BasicCompiler.Compile(BasicCompiler.ReadSourceFile(fullPath), fullPath, catalog.Functions, out _);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string[] externalPaths;
        using (var discovery = new ExternalAssemblyLoadContext())
            externalPaths = discovery.Discover(catalog.Functions.ReferencePaths).ToArray();

        var platformAssemblies = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("The host runtime does not expose platform references.");
        var platformPaths = platformAssemblies.Split(Path.PathSeparator).Distinct(comparer).ToArray();
        var platformSet = new HashSet<string>(platformPaths, comparer);
        var references = platformPaths.Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Concat(externalPaths.Where(path => !platformSet.Contains(path))
                .Select(path => (MetadataReference)MetadataReference.CreateFromImage(File.ReadAllBytes(path), filePath: path)));

        var generatedPath = Path.ChangeExtension(fullPath, ".generated.cs");
        var syntax = CSharpSyntaxTree.ParseText(
            SourceText.From(generated, Encoding.UTF8),
            new CSharpParseOptions(LanguageVersion.CSharp14), generatedPath);
        var compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(fullPath), [syntax], references,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication,
                optimizationLevel: OptimizationLevel.Release, checkOverflow: false,
                deterministic: true, mainTypeName: "BlitzProgram"));

        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        var emit = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (!emit.Success)
            throw new InvalidOperationException(CSharpDiagnostics.Errors(emit.Diagnostics));

        return ExecuteBytes(pe.ToArray(), pdb.ToArray(), Path.GetDirectoryName(fullPath)!, null,
            externalPaths, catalog.NativeLibraries, programArgs, error);
    }

    private static int ExecuteBytes(byte[] peBytes, byte[]? pdbBytes, string programDirectory, string? assemblyPathForResolver,
        IReadOnlyList<string>? explicitManagedPaths, IReadOnlyList<string>? explicitNativePaths, string[] programArgs, TextWriter error)
    {
        var previousDirectory = AppContext.GetData(ProgramDirectoryKey);
        var previousExitCode = Environment.ExitCode;
        AppContext.SetData(ProgramDirectoryKey, programDirectory);
        Environment.ExitCode = 0;
        var context = new ProgramAssemblyLoadContext(programDirectory, assemblyPathForResolver, explicitManagedPaths, explicitNativePaths);
        try
        {
            using var peStream = new MemoryStream(peBytes, writable: false);
            using var pdbStream = pdbBytes is null ? null : new MemoryStream(pdbBytes, writable: false);
            var assembly = context.LoadFromStream(peStream, pdbStream);
            var entry = assembly.EntryPoint ?? throw new InvalidOperationException("Assembly has no entry point.");
            var parameters = entry.GetParameters();
            var result = entry.Invoke(null, parameters.Length == 0 ? null : [programArgs]);
            if (result is Task task)
            {
                task.GetAwaiter().GetResult();
                result = task.GetType().IsGenericType ? task.GetType().GetProperty("Result")!.GetValue(task) : null;
            }
            Console.Out.Flush();
            Console.Error.Flush();
            return result is int code ? code : Environment.ExitCode;
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException { InnerException: { } target } ? target : exception;
            Console.Out.Flush();
            error.WriteLine("Unhandled exception. " + inner);
            error.Flush();
            return 134;
        }
        finally
        {
            Environment.ExitCode = previousExitCode;
            AppContext.SetData(ProgramDirectoryKey, previousDirectory);
            context.Unload();
        }
    }

    private sealed class ProgramAssemblyLoadContext : AssemblyLoadContext
    {
        private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        private readonly string programDirectory;
        private readonly AssemblyDependencyResolver? resolver;
        private readonly HashSet<string> frameworkAssemblies = ExternalAssemblyLoadContext.GetFrameworkAssemblyNames();
        private readonly Dictionary<string, string> explicitManaged = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> explicitNative = new(PathComparer);
        private readonly Dictionary<string, Assembly> loadedManaged = new(PathComparer);

        internal ProgramAssemblyLoadContext(string programDirectory, string? assemblyPathForResolver,
            IReadOnlyList<string>? explicitManagedPaths, IReadOnlyList<string>? explicitNativePaths)
            : base("BlitzProgram-" + Guid.NewGuid().ToString("N"), isCollectible: true)
        {
            this.programDirectory = programDirectory;
            if (assemblyPathForResolver is not null)
            {
                try { resolver = new AssemblyDependencyResolver(assemblyPathForResolver); }
                catch { resolver = null; }
            }
            if (explicitManagedPaths is not null)
            {
                foreach (var path in explicitManagedPaths)
                    explicitManaged[Path.GetFileNameWithoutExtension(path)] = Path.GetFullPath(path);
            }
            if (explicitNativePaths is not null)
            {
                foreach (var path in explicitNativePaths)
                {
                    var full = Path.GetFullPath(path);
                    explicitNative[Path.GetFileName(full)] = full;
                    explicitNative[Path.GetFileNameWithoutExtension(full)] = full;
                }
            }
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (simpleName is null || frameworkAssemblies.Contains(simpleName)) return null;
            if (simpleName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;

            if (explicitManaged.TryGetValue(simpleName, out var explicitPath))
                return LoadManagedInMemory(explicitPath);

            var resolved = resolver?.ResolveAssemblyToPath(assemblyName);
            if (resolved is not null && File.Exists(resolved))
                return LoadManagedInMemory(resolved);

            var candidate = Path.Combine(programDirectory, simpleName + ".dll");
            if (File.Exists(candidate))
                return LoadManagedInMemory(candidate);

            // Fail explicitly rather than falling back to BlitzCS.CLI's own directory.
            throw new FileNotFoundException($"Could not load assembly '{simpleName}' from '{programDirectory}'.", simpleName + ".dll");
        }

        protected override nint LoadUnmanagedDll(string unmanagedDllName)
        {
            if (explicitNative.TryGetValue(unmanagedDllName, out var explicitPath)
                || explicitNative.TryGetValue(Path.GetFileName(unmanagedDllName), out explicitPath)
                || explicitNative.TryGetValue(Path.GetFileNameWithoutExtension(unmanagedDllName), out explicitPath))
                return LoadUnmanagedDllFromPath(explicitPath);

            var resolved = resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
            if (resolved is not null && File.Exists(resolved))
                return LoadUnmanagedDllFromPath(resolved);

            foreach (var candidateName in UnmanagedCandidates(unmanagedDllName))
            {
                var candidate = Path.Combine(programDirectory, candidateName);
                if (File.Exists(candidate))
                    return LoadUnmanagedDllFromPath(candidate);
            }

            return nint.Zero;
        }

        private Assembly LoadManagedInMemory(string path)
        {
            path = Path.GetFullPath(path);
            if (loadedManaged.TryGetValue(path, out var existing)) return existing;
            using var pe = new MemoryStream(File.ReadAllBytes(path), writable: false);
            var pdbPath = Path.ChangeExtension(path, ".pdb");
            using var pdb = File.Exists(pdbPath) ? new MemoryStream(File.ReadAllBytes(pdbPath), writable: false) : null;
            var assembly = LoadFromStream(pe, pdb);
            loadedManaged[path] = assembly;
            return assembly;
        }

        private static IEnumerable<string> UnmanagedCandidates(string name)
        {
            yield return name;
            if (OperatingSystem.IsWindows())
            {
                if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) yield return name + ".dll";
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (!name.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
                {
                    yield return name + ".dylib";
                    yield return "lib" + name + ".dylib";
                }
            }
            else
            {
                if (!name.EndsWith(".so", StringComparison.OrdinalIgnoreCase))
                {
                    yield return name + ".so";
                    yield return "lib" + name + ".so";
                }
            }
        }
    }
}
