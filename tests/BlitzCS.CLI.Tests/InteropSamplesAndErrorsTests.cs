using System.Diagnostics;
using System.Text.Json;
using BlitzCS.CLI;
using BlitzCS.LegacyRuntime;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class InteropSamplesAndErrorsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "blitzcs-interop-e2e-" + Guid.NewGuid());

    public InteropSamplesAndErrorsTests() => Directory.CreateDirectory(directory);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlitzCS.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public static IEnumerable<object[]> HybridSamples()
    {
        yield return ["answer.bb", "42"];
        yield return ["typed.bb", "42\n3.5\n[Blitz] C#"];
        yield return ["legacy-loops.bb", "15"];
        yield return ["objects.bb", "42\n1"];
        yield return [Path.Combine("MultiFile", "main.bb"), "42"];
        yield return [Path.Combine("Handles", "main.bb"), "42\n-1\n0"];
        yield return [Path.Combine("FixedVectors", "main.bb"), "42\n3.5"];
    }

    [Theory]
    [MemberData(nameof(HybridSamples))]
    public async Task HybridSampleCompilesAndRuns(string relativeSample, string expectedOutput)
    {
        var samplePath = Path.Combine(RepoRoot(), "samples", "Hybrid", relativeSample);
        Assert.True(File.Exists(samplePath), $"Missing sample: {samplePath}");
        var output = Path.Combine(directory, Path.GetFileNameWithoutExtension(relativeSample) + "_" + Guid.NewGuid().ToString("N") + ".dll");
        using var errors = new StringWriter();
        var code = CliApplication.Run(["build", samplePath, "-o", output], TextWriter.Null, errors);
        Assert.True(code == 0, $"Failed to compile {relativeSample}: {errors}");

        var run = await Execute(output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Stderr);
        Assert.Equal(expectedOutput + "\n", run.Stdout);
    }

    [Fact]
    public async Task BankHandlesRoundTripBetweenBasicAndCSharpViaLegacyRuntime()
    {
        var assemblyPath = typeof(LegacyBanks).Assembly.Location;
        var catalog = Path.Combine(directory, "banks.json");
        File.WriteAllText(catalog, JsonSerializer.Serialize(new
        {
            functions = new object[]
            {
                new { name = "CreateBank", assembly = assemblyPath, type = "BlitzCS.LegacyRuntime.LegacyBanks", method = "CreateBank", parameters = new[] { "Integer" } },
                new { name = "BankSize", assembly = assemblyPath, type = "BlitzCS.LegacyRuntime.LegacyBanks", method = "BankSize", parameters = new[] { "Integer" } },
                new { name = "PokeInt", assembly = assemblyPath, type = "BlitzCS.LegacyRuntime.LegacyBanks", method = "PokeInt", parameters = new[] { "Integer", "Integer", "Integer" } },
                new { name = "PeekInt", assembly = assemblyPath, type = "BlitzCS.LegacyRuntime.LegacyBanks", method = "PeekInt", parameters = new[] { "Integer", "Integer" } },
                new { name = "FreeBank", assembly = assemblyPath, type = "BlitzCS.LegacyRuntime.LegacyBanks", method = "FreeBank", parameters = new[] { "Integer" } },
            }
        }));
        var source = """
            <?cs module
            public static class BankBridge
            {
                public static int Transform(int bank)
                {
                    int v = BlitzCS.LegacyRuntime.LegacyBanks.PeekInt(bank, 0);
                    BlitzCS.LegacyRuntime.LegacyBanks.PokeInt(bank, 0, v + 2);
                    return BlitzCS.LegacyRuntime.LegacyBanks.BankSize(bank);
                }
            }
            ?>
            Local bank% = CreateBank(16)
            PokeInt bank, 0, 40
            Print CS::BankBridge.Transform(bank)
            Print PeekInt(bank, 0)
            FreeBank bank
            """;
        var sourcePath = Path.Combine(directory, "banks-interop.bb");
        var output = Path.Combine(directory, "banks-interop.dll");
        File.WriteAllText(sourcePath, source);
        using var errors = new StringWriter();
        var code = CliApplication.Run(["build", sourcePath, "-o", output, "--externals", catalog], TextWriter.Null, errors);
        Assert.True(code == 0, errors.ToString());

        var run = await Execute(output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Stderr);
        Assert.Equal("16\n42\n", run.Stdout);
    }

    [Theory]
    [InlineData("static", "Print CS::Boom.ThrowStatic()", "static-boom")]
    [InlineData("ctor", "Local b.CS::Boom = CS::New Boom(1)", "ctor-boom")]
    [InlineData("instance", "Local b.CS::Boom = CS::New Boom()\nPrint CS::(b).ThrowInst()", "inst-boom")]
    [InlineData("getter", "Print CS::Boom.BadGetter", "getter-boom")]
    [InlineData("setter", "CS::Boom.BadSetter = 7", "setter-boom")]
    [InlineData("inline", "<?cs throw new System.InvalidOperationException(\"inline-boom\"); ?>", "inline-boom")]
    public async Task CSharpExceptionsFromAllEntryKindsReportSourceAndPriorOutput(string kind, string statement, string marker)
    {
        var source = $$"""
            <?cs module
            public sealed class Boom
            {
                public Boom() { }
                public Boom(int trigger) => throw new System.InvalidOperationException("ctor-boom");
                public static int ThrowStatic() => throw new System.InvalidOperationException("static-boom");
                public int ThrowInst() => throw new System.InvalidOperationException("inst-boom");
                public static int BadGetter => throw new System.InvalidOperationException("getter-boom");
                public static int BadSetter { get => 0; set => throw new System.InvalidOperationException("setter-boom"); }
            }
            ?>
            Print "before-{{kind}}"
            {{statement}}
            Print "after-{{kind}}"
            """;
        var sourcePath = Path.Combine(directory, $"{kind}-err.bb");
        var output = Path.Combine(directory, $"{kind}-err.dll");
        File.WriteAllText(sourcePath, source);
        using var errors = new StringWriter();
        var code = CliApplication.Run(["build", sourcePath, "-o", output], TextWriter.Null, errors);
        Assert.True(code == 0, errors.ToString());

        var run = await Execute(output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal($"before-{kind}\n", run.Stdout);
        Assert.Contains($"Error!: {marker}", run.Stderr);
        Assert.Contains("InvalidOperationException", run.Stderr);
        Assert.Contains(marker, run.Stderr);
        Assert.Contains($"{kind}-err.bb", run.Stderr);
    }

    [Fact]
    public async Task MultiFileMixedProjectSharesTypesArraysAndInstancesAndReportsIncludedErrors()
    {
        var models = Path.Combine(directory, "models.bb");
        File.WriteAllText(models, """
            <?cs
            namespace Mix
            {
                public sealed class Counter
                {
                    public int Value { get; set; }
                    public int Add(int delta, int scale = 2) { Value += delta * scale; return Value; }
                }
            }
            ?>
            Type Unit
              Field hp%
            End Type
            Dim grid%(2, 2, 2)
            """);
        var logic = Path.Combine(directory, "logic.bb");
        File.WriteAllText(logic, """
            <?cs
            public static class Logic
            {
                public static int Total()
                {
                    int sum = BB.Arrays.@grid[1, 1, 1];
                    foreach (var u in BB.Types.unit.Each()) sum += u.@hp;
                    return sum;
                }
            }
            ?>
            Function Spawn%(hp%)
              u.Unit = New Unit
              u\hp = hp
              Return Handle(u)
            End Function
            """);
        var main = Path.Combine(directory, "main.bb");
        File.WriteAllText(main, """
            Include "models.bb"
            Include "logic.bb"
            Local c.CS::Mix.Counter = CS::New Mix.Counter()
            CS::(c).Value = 10
            grid(1, 1, 1) = CS::(c).Add(5)
            Spawn(22)
            Print CS::Logic.Total()
            """);
        var output = Path.Combine(directory, "mix.dll");
        using var errors = new StringWriter();
        var code = CliApplication.Run(["build", main, "-o", output], TextWriter.Null, errors);
        Assert.True(code == 0, errors.ToString());
        var run = await Execute(output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("42\n", run.Stdout);
        Assert.Equal("", run.Stderr);

        // Included error carries code, message and exact included file/line.
        var bad = Path.Combine(directory, "bad.bb");
        File.WriteAllText(bad, "Print 1\nPrint CS::Logic.Missing()\n");
        var badMain = Path.Combine(directory, "bad-main.bb");
        File.WriteAllText(badMain, "Include \"models.bb\"\nInclude \"logic.bb\"\nInclude \"bad.bb\"\n");
        using var badErrors = new StringWriter();
        var badCode = CliApplication.Run(["build", badMain, "-o", Path.Combine(directory, "bad.dll")], TextWriter.Null, badErrors);
        Assert.Equal(1, badCode);
        Assert.Contains(bad + "(2,", badErrors.ToString());
        Assert.Contains("BCS1008", badErrors.ToString());
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> Execute(string assembly)
    {
        var start = TestProgramRunner.CreateStartInfo(assembly);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, (await stdout).Replace("\r\n", "\n"), await stderr);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
