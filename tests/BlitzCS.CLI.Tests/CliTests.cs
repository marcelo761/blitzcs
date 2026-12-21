using System.Diagnostics;
using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "blitzcs-cli-" + Guid.NewGuid());

    public CliTests() => Directory.CreateDirectory(directory);

    [Fact]
    public async Task BasicBuildRunsAsStandaloneDotNetProgram()
    {
        var source = Path.Combine(directory, "legacy.bb");
        var assembly = Path.Combine(directory, "legacy.dll");
        await File.WriteAllTextAsync(source,
            "; BlitzBasic original syntax\r\nValue% = 2 + 3 * 4\r\npRiNt vAlUe\r\nPrint \"Hello; BlitzCS\" : End\r\nPrint 99\r\n");
        var errors = new StringWriter();
        Assert.Equal(0, CliApplication.Run(["build", source, "-o", assembly], new StringWriter(), errors));
        Assert.Equal("", errors.ToString());
        var start = TestProgramRunner.CreateStartInfo(assembly);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, process.ExitCode);
        Assert.Equal("14" + Environment.NewLine + "Hello; BlitzCS" + Environment.NewLine, await stdout);
        Assert.Equal("", await stderr);
    }

    [Fact]
    public void InvalidInputReturnsDiagnosticWithoutAssembly()
    {
        var source = Path.Combine(directory, "invalid.bb");
        var assembly = Path.Combine(directory, "invalid.dll");
        File.WriteAllText(source, "Print (\n");
        var errors = new StringWriter();
        Assert.Equal(1, CliApplication.Run(["build", source, "-o", assembly], new StringWriter(), errors));
        Assert.Contains("invalid.bb", errors.ToString());
        Assert.False(File.Exists(assembly));
    }

    [Fact]
    public void InvalidArgumentsReturnUsageError()
    {
        var errors = new StringWriter();
        Assert.Equal(2, CliApplication.Run(["build"], new StringWriter(), errors));
        Assert.Contains("Usage:", errors.ToString());
    }

    [Fact]
    public void SyntaxCheckDoesNotClaimExternalBindingOrEmitAssembly()
    {
        var source = Path.Combine(directory, "engine.bb");
        File.WriteAllText(source, "Graphics3D 800,600\n");
        var output = new StringWriter();
        var errors = new StringWriter();
        Assert.Equal(0, CliApplication.Run(["check-syntax", source], output, errors));
        Assert.Contains("were not checked", output.ToString());
        Assert.Equal("", errors.ToString());
        Assert.Single(Directory.GetFiles(directory));
        Assert.Equal(1, CliApplication.Run(["build", source, "-o", Path.Combine(directory, "engine.dll")], new StringWriter(), errors));
        Assert.Contains("Graphics3D", errors.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SyntaxCheckReportsOriginalIncludedFile()
    {
        var source = Path.Combine(directory, "main.bb");
        var included = Path.Combine(directory, "broken.bb");
        File.WriteAllText(source, "Include \"broken.bb\"\n");
        File.WriteAllText(included, "Print (\n");
        var errors = new StringWriter();
        Assert.Equal(1, CliApplication.Run(["check-syntax", source], new StringWriter(), errors));
        Assert.Contains("broken.bb(1,", errors.ToString());
        Assert.Equal(2, Directory.GetFiles(directory).Length);
    }

    [Theory]
    [InlineData("Print 2 + 3 * 4", "14")]
    [InlineData("Print (2 + 3) * 4", "20")]
    [InlineData("Print -7 / 2", "-3")]
    [InlineData("Print 7 / -2", "-3")]
    [InlineData("Print missing%", "0")]
    [InlineData("a=8 : A%=a+1 : Print a", "9")]
    [InlineData("Print 2147483647 + 1", "-2147483648")]
    [InlineData("Print \"C:\\temp;file\"", "C:\\temp;file")]
    public async Task GeneratedProgramComputesExpectedValues(string basic, string expected)
    {
        var source = Path.Combine(directory, "with spaces.bb");
        var assembly = Path.Combine(directory, "with spaces.dll");
        await File.WriteAllTextAsync(source, basic);
        var errors = new StringWriter();
        var code = CliApplication.Run(["build", source, "-o", assembly], new StringWriter(), errors);
        Assert.True(code == 0, errors.ToString());
        var start = TestProgramRunner.CreateStartInfo(assembly);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, process.ExitCode);
        Assert.Equal(expected + Environment.NewLine, await stdout);
        Assert.Equal("", await stderr);
    }

    [Fact]
    public async Task RunExecutesSourceAndEmittedAssemblyInMemory()
    {
        var source = Path.Combine(directory, "hello.bb");
        File.WriteAllText(source, """
            <?cs module
            public static class Helper { public static int Add(int a, int b) => a + b; }
            ?>
            Print CS::Helper.Add(20, 22)
            """);

        var cliAssembly = Path.Combine(AppContext.BaseDirectory, "BlitzCS.CLI.dll");
        var sourceStart = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        sourceStart.ArgumentList.Add(cliAssembly);
        sourceStart.ArgumentList.Add("run");
        sourceStart.ArgumentList.Add(source);
        using (var sourceProcess = Process.Start(sourceStart)!)
        {
            var stdout = sourceProcess.StandardOutput.ReadToEndAsync();
            var stderr = sourceProcess.StandardError.ReadToEndAsync();
            await sourceProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(0, sourceProcess.ExitCode);
            Assert.Equal("42" + Environment.NewLine, await stdout);
            Assert.Equal("", await stderr);
        }

        var failing = Path.Combine(directory, "failing.bb");
        var assembly = Path.Combine(directory, "failing.dll");
        File.WriteAllText(failing, "<?cs\nthrow new System.InvalidOperationException(\"boom\");\n?>\n");
        Assert.Equal(0, CliApplication.Run(["build", failing, "-o", assembly], new StringWriter(), new StringWriter()));
        using var failProcess = Process.Start(TestProgramRunner.CreateStartInfo(assembly))!;
        var failOut = failProcess.StandardOutput.ReadToEndAsync();
        var failErr = failProcess.StandardError.ReadToEndAsync();
        await failProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, failProcess.ExitCode);
        Assert.Equal("", await failOut);
        var errorText = await failErr;
        Assert.Contains("Error!: boom", errorText);
        Assert.Contains("boom", errorText);
        Assert.Contains("failing.bb:line 2", errorText);
    }

    public void Dispose() => Directory.Delete(directory, true);
}
