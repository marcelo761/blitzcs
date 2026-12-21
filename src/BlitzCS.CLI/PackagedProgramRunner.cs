using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BlitzCS.Compiler;

namespace BlitzCS.CLI;

internal static class PackagedProgramRunner
{
    internal static string GetCacheDirectory(string sourcePath, CompilationTarget target)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var name = Path.GetFileNameWithoutExtension(fullSourcePath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fullSourcePath.ToLowerInvariant())))[..16];
        return Path.Combine(Path.GetTempPath(), "blitzcs-run", hash, target.CanonicalName(), name);
    }

    internal static int Run(string sourcePath, IReadOnlyList<string> externalPaths, CompilationTarget target,
        string[] programArgs, TextWriter output, TextWriter error)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var programDirectory = Path.GetDirectoryName(fullSourcePath)!;
        var name = Path.GetFileNameWithoutExtension(fullSourcePath);
        var destination = GetCacheDirectory(fullSourcePath, target);

        var excludedDecls = ExternalCatalog.CollectReferencedDeclsPaths(externalPaths);
        var autoDecls = UserLibResolver.DiscoverDeclsFiles(fullSourcePath, excludedDecls);
        using var packageCatalog = externalPaths.Count > 0 || autoDecls.Count > 0
            ? ExternalCatalog.LoadMany(externalPaths, target.CanonicalName(), isPackageBuild: true,
                autoUserLibDecls: autoDecls, programDirectory: programDirectory)
            : new ExternalCatalogResult(ExternalFunctionRegistry.Empty, []);
        var code = BasicCompiler.Compile(File.ReadAllText(fullSourcePath), fullSourcePath, packageCatalog.Functions, out var inputs);
        ApplicationPublisher.Build(code, destination, name, target, packageCatalog,
            inputs.Concat(packageCatalog.InputPaths ?? []), TextWriter.Null, error,
            assets: null, graphical: false, singleFile: false);

        var executable = Path.Combine(destination, name + (target.IsWindows() ? ".exe" : ""));
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = programDirectory,
            UseShellExecute = false
        };
        start.Environment["BLITZCS_WORKING_DIRECTORY"] = programDirectory;
        foreach (var arg in programArgs)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start '{executable}'.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
