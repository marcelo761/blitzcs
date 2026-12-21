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
        var source = Path.Combine(sourceDir, "probe.bb");
        await File.WriteAllTextAsync(source,
            "<?cs Console.WriteLine(IntPtr.Size); Console.WriteLine(System.IO.File.ReadAllText(\"data.txt\")); ?>\nEnd\n");

        var first = await fixture.RunCli("run", source, "--target", "Win32");
        Assert.True(first.ExitCode == 0, $"First run failed ({first.ExitCode}): {first.StandardError}");
        Assert.Equal("4\nok\n", NormalizeLineEndings(first.StandardOutput));

        var second = await fixture.RunCli("run", source, "--target", "Win32");
        Assert.True(second.ExitCode == 0, $"Second run failed ({second.ExitCode}): {second.StandardError}");
        Assert.Equal("4\nok\n", NormalizeLineEndings(second.StandardOutput));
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

        var result = await fixture.RunCli("run", source, "--target", "Win32");
        Assert.Equal(7, result.ExitCode);
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
}
