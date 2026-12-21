using System.Diagnostics;
using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class GotoGosubLanguageTests
{
    [Fact]
    public async Task ExecutesGotoGosubAndSharedRestoreLabelsAcrossInclude()
    {
        var result = await BuildAndRun("""
            Data 10
            .shared
            Data 20
            Restore shared
            Local value%
            Read value
            Print value
            Goto afterSkip
            Print "skipped"
            .afterSkip
            For i% = 1 To 2
                Gosub subInInclude
            Next
            End
            Include "subs.bb"
            """, [("subs.bb", """
                .subInInclude
                Print "sub"
                Return
                """)]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Lines("20", "sub", "sub"), result.Stdout);
        Assert.Equal("", result.Stderr);
    }

    [Fact]
    public async Task ReturnWithoutGosubFailsWithExplicitRuntimeError()
    {
        var result = await BuildAndRun("Return\n");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Error!: ", result.Stderr);
        Assert.Contains("Return without Gosub", result.Stderr);
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> BuildAndRun(
        string source, IReadOnlyList<(string Name, string Source)>? includes = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "blitzcs-gotogosub-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            if (includes is not null)
                foreach (var (name, text) in includes)
                    await File.WriteAllTextAsync(Path.Combine(directory, name), text);
            var input = Path.Combine(directory, "main.bb");
            var output = Path.Combine(directory, "main.dll");
            await File.WriteAllTextAsync(input, source);
            using var errors = new StringWriter();
            var build = CliApplication.Run(["build", input, "-o", output], TextWriter.Null, errors);
            Assert.True(build == 0, errors.ToString());

            var start = TestProgramRunner.CreateStartInfo(output);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
            return (process.ExitCode, await stdout, await stderr);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string Lines(params string[] values) => string.Join(Environment.NewLine, values) + Environment.NewLine;
}
