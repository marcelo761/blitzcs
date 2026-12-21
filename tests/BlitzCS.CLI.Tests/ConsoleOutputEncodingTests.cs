using System.Diagnostics;
using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class ConsoleOutputEncodingTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "blitzcs-cp1252-out-" + Guid.NewGuid());

    public ConsoleOutputEncodingTests() => Directory.CreateDirectory(directory);

    [Fact]
    public async Task PrintAndConsoleWriteEmitExactCp1252Bytes()
    {
        var source = """
            Print "A" + Chr(128) + Chr(129) + Chr(141) + Chr(143) + Chr(144) + Chr(157) + Chr(255)
            CS::System.Console.Write("B" + Chr(128))
            """;
        var sourcePath = Path.Combine(directory, "cp1252.bb");
        var assembly = Path.Combine(directory, "cp1252.dll");
        var catalog = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples", "Native", "blitz3dcs.json"));
        await File.WriteAllTextAsync(sourcePath, source);
        var errors = new StringWriter();
        var code = CliApplication.Run(["build", sourcePath, "-o", assembly, "--externals", catalog], new StringWriter(), errors);
        Assert.True(code == 0, errors.ToString());

        var newline = System.Text.Encoding.ASCII.GetBytes(Environment.NewLine);
        byte[] expected = [0x41, 0x80, 0x81, 0x8D, 0x8F, 0x90, 0x9D, 0xFF, .. newline, 0x42, 0x80];

        var directBytes = await RunRawBytes(assembly, null);
        Assert.Equal(expected, directBytes);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(expected, await RunRawBytes(assembly, 850));
            Assert.Equal(expected, await RunRawBytes(assembly, 65001));
        }
    }

    private static async Task<byte[]> RunRawBytes(string assembly, int? codePage)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var start = codePage is null
            ? new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            }
            : new ProcessStartInfo("cmd.exe")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
        start.Environment["BLITZCS_ERROR_DIALOG"] = "0";
        if (codePage is null)
        {
            start.ArgumentList.Add(assembly);
        }
        else
        {
            start.Arguments = $"/c \"chcp {codePage} >nul & \"{dotnet}\" \"{assembly}\"\"";
        }

        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        await copy;
        var errText = await stderr;
        Assert.True(process.ExitCode == 0, errText);
        return output.ToArray();
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
