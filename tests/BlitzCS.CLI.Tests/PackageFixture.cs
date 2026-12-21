using System.Diagnostics;
using System.Reflection;
using Xunit;

namespace BlitzCS.CLI.Tests;

internal sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

internal sealed class PublishFactAttribute : FactAttribute
{
    internal const string OptInVariable = "BLITZCS_TEST_PUBLISH";

    public PublishFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(OptInVariable) != "1")
            Skip = $"Set {OptInVariable}=1 to run this publish integration test.";
    }
}

internal sealed class PackageFixture : IDisposable
{
    public string WorkingDirectory { get; } = Path.Combine(Path.GetTempPath(), "blitzcs-package-" + Guid.NewGuid().ToString("N"));
    public string SourcePath => Path.Combine(WorkingDirectory, "hello.bb");

    public PackageFixture()
    {
        Directory.CreateDirectory(WorkingDirectory);
        File.WriteAllText(SourcePath, "Print 42\n");
    }

    public Task<ProcessResult> RunCli(params string[] arguments) => RunCli(new Dictionary<string, string>(), arguments);

    public async Task<ProcessResult> RunCli(IReadOnlyDictionary<string, string> environment, params string[] arguments)
    {
        var cliAssembly = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "BlitzCS.CLI.dll");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(cliAssembly);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in environment) start.Environment[name] = value;

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    public async Task<ProcessResult> RunWindowsExecutable(string executable, string standardInput)
    {
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? executable : "wine")
        {
            WorkingDirectory = WorkingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (!OperatingSystem.IsWindows()) start.ArgumentList.Add(executable);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (standardInput.Length > 0) await process.StandardInput.WriteLineAsync(standardInput);
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    public void Dispose() => Directory.Delete(WorkingDirectory, recursive: true);
}
