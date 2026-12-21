using BlitzCS.Compiler;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class PackagedRunTests
{
    [PublishFact]
    public async Task RunWin32ExecutesAsX86FromTheSourceDirectory()
    {
        using var fixture = new PackageFixture();
        var sourceDir = Path.Combine(fixture.WorkingDirectory, "dir with 'quote");
        Directory.CreateDirectory(sourceDir);
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "data.txt"), "ok");
        var source = Path.Combine(sourceDir, "Dave's probe.bb");
        await File.WriteAllTextAsync(source,
            "<?cs Console.WriteLine(IntPtr.Size); Console.WriteLine(System.IO.File.ReadAllText(\"data.txt\")); ?>\nEnd\n");

        try
        {
            var first = await fixture.RunCli("run", source, "--target", "Win32");
            Assert.True(first.ExitCode == 0, $"First run failed ({first.ExitCode}): {first.StandardError}");
            Assert.Equal("4\nok\n", NormalizeLineEndings(first.StandardOutput));

            var second = await fixture.RunCli("run", source, "--target", "Win32");
            Assert.True(second.ExitCode == 0, $"Second run failed ({second.ExitCode}): {second.StandardError}");
            Assert.Equal("4\nok\n", NormalizeLineEndings(second.StandardOutput));
        }
        finally
        {
            DeleteCache(source, CompilationTarget.Win32);
        }
    }

    [PublishFact]
    public async Task RunWin64StaysInMemory()
    {
        using var fixture = new PackageFixture();
        await File.WriteAllTextAsync(Path.Combine(fixture.WorkingDirectory, "data.txt"), "ok");
        var source = Path.Combine(fixture.WorkingDirectory, "probe.bb");
        await File.WriteAllTextAsync(source,
            "<?cs Console.WriteLine(IntPtr.Size); Console.WriteLine(System.IO.File.ReadAllText(\"data.txt\")); ?>\nEnd\n");

        var result = await fixture.RunCli("run", source, "--target", "Win64");
        Assert.True(result.ExitCode == 0, $"Win64 run failed ({result.ExitCode}): {result.StandardError}");
        Assert.StartsWith("8\n", NormalizeLineEndings(result.StandardOutput), StringComparison.Ordinal);
    }

    [PublishFact]
    public async Task RunWin32ReturnsTheProgramExitCode()
    {
        using var fixture = new PackageFixture();
        var source = Path.Combine(fixture.WorkingDirectory, "exitcode.bb");
        await File.WriteAllTextAsync(source, "<?cs Environment.Exit(7); ?>\n");

        try
        {
            var result = await fixture.RunCli("run", source, "--target", "Win32");
            Assert.Equal(7, result.ExitCode);
        }
        finally
        {
            DeleteCache(source, CompilationTarget.Win32);
        }
    }

    [PublishFact]
    public async Task RunAutoSelectsWin32For32BitUserLib()
    {
        using var fixture = new PackageFixture();
        var userlibsDir = Path.Combine(fixture.WorkingDirectory, "userlibs");
        Directory.CreateDirectory(userlibsDir);
        await File.WriteAllBytesAsync(Path.Combine(userlibsDir, "mymath32.dll"), GenericUserLibTests.NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        await File.WriteAllTextAsync(Path.Combine(userlibsDir, "mymath32.decls"), ".lib \"mymath32.dll\"\nAddInts%(a%, b%)\nMulAdd%(a%, b%, c%)\n");
        var source = Path.Combine(fixture.WorkingDirectory, "auto32.bb");
        await File.WriteAllTextAsync(source, "<?cs Console.WriteLine(IntPtr.Size); ?>\nEnd\n");

        try
        {
            var result = await fixture.RunCli("run", source);
            Assert.True(result.ExitCode == 0, $"Auto Win32 run failed ({result.ExitCode}): {result.StandardError}");
            Assert.Equal("4\n", NormalizeLineEndings(result.StandardOutput));
        }
        finally
        {
            DeleteCache(source, CompilationTarget.Win32);
        }
    }

    [PublishFact]
    public async Task RunWin32ForwardsArgumentsAfterDoubleDash()
    {
        using var fixture = new PackageFixture();
        var source = Path.Combine(fixture.WorkingDirectory, "args.bb");
        await File.WriteAllTextAsync(source,
            "<?cs Console.WriteLine(string.Join('|', System.Linq.Enumerable.Skip(System.Environment.GetCommandLineArgs(), 1))); ?>\nEnd\n");

        try
        {
            var result = await fixture.RunCli("run", source, "--target", "Win32", "--", "hello", "world");
            Assert.True(result.ExitCode == 0, $"Win32 args run failed ({result.ExitCode}): {result.StandardError}");
            Assert.Equal("hello|world\n", NormalizeLineEndings(result.StandardOutput));
        }
        finally
        {
            DeleteCache(source, CompilationTarget.Win32);
        }
    }

    private static void DeleteCache(string source, CompilationTarget target)
    {
        var hashDirectory = Path.GetDirectoryName(Path.GetDirectoryName(PackagedProgramRunner.GetCacheDirectory(source, target)))!;
        if (Directory.Exists(hashDirectory))
            Directory.Delete(hashDirectory, recursive: true);
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
}
