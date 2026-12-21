using System.Diagnostics;

namespace BlitzCS.CLI.Tests;

internal static class TestProgramRunner
{
    internal static ProcessStartInfo CreateStartInfo(string assemblyPath, params string[] programArgs) =>
        CreateStartInfo(assemblyPath, null, programArgs);

    internal static ProcessStartInfo CreateStartInfo(string assemblyPath, string? workingDirectory, params string[] programArgs)
    {
        var cliAssembly = Path.Combine(AppContext.BaseDirectory, "BlitzCS.CLI.dll");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.Environment["BLITZCS_ERROR_DIALOG"] = "0";
        if (workingDirectory is not null) start.WorkingDirectory = workingDirectory;
        start.ArgumentList.Add(cliAssembly);
        start.ArgumentList.Add("run");
        start.ArgumentList.Add(assemblyPath);
        if (programArgs.Length > 0)
        {
            start.ArgumentList.Add("--");
            foreach (var arg in programArgs) start.ArgumentList.Add(arg);
        }
        return start;
    }
}
