using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class RuntimeToolchainTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "blitzcs-toolchain-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ToolchainDirectoryIsSearchedFirstAndDescribesTheRuntimePack()
    {
        var toolchain = Path.Combine(_root, "toolchain");
        WriteRuntimePack(Path.Combine(toolchain, "runtime.win-x64"), versionFile: "10.0.99");
        WriteHostPack(Path.Combine(toolchain, "host.win-x64"));
        // A complete cache entry must not win over the toolchain directory.
        WriteRuntimePack(Path.Combine(_root, "nuget", "microsoft.netcore.app.runtime.win-x64", "10.0.16"));
        WriteHostPack(Path.Combine(_root, "nuget", "microsoft.netcore.app.host.win-x64", "10.0.16"));

        var located = RuntimeToolchain.Locate("win-x64", [null, Path.Combine(_root, "missing"), toolchain],
            Path.Combine(_root, "nuget"), dotnet: null, preferred: "10.0.16");

        Assert.NotNull(located);
        Assert.Equal("10.0.99", located.Version);
        Assert.Equal(Path.Combine(toolchain, "host.win-x64", "runtimes", "win-x64", "native", "apphost.exe"), located.AppHost);
        Assert.Equal(Path.Combine(toolchain, "host.win-x64", "runtimes", "win-x64", "native", "singlefilehost.exe"), located.SingleFileHost);
        Assert.Null(located.Crossgen2);
        Assert.Collection(located.Files.OrderBy(file => file.FileName, StringComparer.Ordinal),
            file =>
            {
                Assert.Equal("System.Private.CoreLib.dll", file.FileName);
                Assert.True(file.Managed);
                Assert.Equal("10.0.0.0", file.AssemblyVersion);
                Assert.False(file.DropFromSingleFile);
            },
            file =>
            {
                Assert.Equal("coreclr.dll", file.FileName);
                Assert.False(file.Managed);
                Assert.Equal("10.0.1626.57010", file.FileVersion);
                Assert.True(file.DropFromSingleFile);
            });
    }

    [Fact]
    public void CacheRuntimeNeedsAHostFromTheSameRelease()
    {
        var nuget = Path.Combine(_root, "nuget");
        var dotnet = Path.Combine(_root, "dotnet");
        WriteRuntimePack(Path.Combine(nuget, "microsoft.netcore.app.runtime.win-x64", "10.0.16"));
        WriteHostPack(Path.Combine(nuget, "microsoft.netcore.app.host.win-x64", "10.0.15"));

        Assert.Null(RuntimeToolchain.Locate("win-x64", [], nuget, dotnet, "10.0.16"));

        // The .NET installation's packs folder supplies hosts too.
        var installedHost = Path.Combine(dotnet, "packs", "Microsoft.NETCore.App.Host.win-x64", "10.0.16");
        WriteHostPack(installedHost);
        var located = RuntimeToolchain.Locate("win-x64", [], nuget, dotnet, "10.0.16");

        Assert.NotNull(located);
        Assert.Equal("10.0.16", located.Version);
        Assert.StartsWith(installedHost, located.AppHost, StringComparison.Ordinal);
    }

    [Fact]
    public void CacheVersionIsTheRunningOneOrTheHighestOfTheSameMajor()
    {
        var nuget = Path.Combine(_root, "nuget");
        foreach (var version in new[] { "10.0.2", "10.0.10", "11.0.0" })
        {
            WriteRuntimePack(Path.Combine(nuget, "microsoft.netcore.app.runtime.win-x64", version));
            WriteHostPack(Path.Combine(nuget, "microsoft.netcore.app.host.win-x64", version));
            Directory.CreateDirectory(Path.Combine(nuget, "microsoft.netcore.app.crossgen2." + HostRid(), version, "tools"));
            File.WriteAllText(Path.Combine(nuget, "microsoft.netcore.app.crossgen2." + HostRid(), version, "tools",
                OperatingSystem.IsWindows() ? "crossgen2.exe" : "crossgen2"), "");
        }

        // 10.0.10 sorts below 10.0.2 as text; versions must compare numerically, and 11.0 is another major.
        var highest = RuntimeToolchain.Locate("win-x64", [], nuget, null, "10.0.16");
        Assert.Equal("10.0.10", highest?.Version);
        Assert.Contains(Path.Combine("10.0.10", "tools"), highest!.Crossgen2, StringComparison.Ordinal);
        Assert.Equal("10.0.2", RuntimeToolchain.Locate("win-x64", [], nuget, null, "10.0.2")?.Version);
    }

    [Fact]
    public void RuntimePackWithAMissingListedFileIsRejected()
    {
        var toolchain = Path.Combine(_root, "toolchain");
        var runtime = Path.Combine(toolchain, "runtime.win-x64");
        WriteRuntimePack(runtime);
        WriteHostPack(Path.Combine(toolchain, "host.win-x64"));
        File.Delete(Path.Combine(runtime, "runtimes", "win-x64", "native", "coreclr.dll"));

        var failure = Assert.Throws<FileNotFoundException>(() =>
            RuntimeToolchain.Locate("win-x64", [toolchain], Path.Combine(_root, "nuget"), null, "10.0.16"));
        Assert.Contains("coreclr.dll", failure.Message, StringComparison.Ordinal);
    }

    private static string HostRid() =>
        (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" +
        System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    private static void WriteRuntimePack(string directory, string? versionFile = null)
    {
        Directory.CreateDirectory(Path.Combine(directory, "data"));
        Directory.CreateDirectory(Path.Combine(directory, "runtimes", "win-x64", "lib", "net10.0"));
        Directory.CreateDirectory(Path.Combine(directory, "runtimes", "win-x64", "native"));
        File.WriteAllText(Path.Combine(directory, "runtimes", "win-x64", "lib", "net10.0", "System.Private.CoreLib.dll"), "");
        File.WriteAllText(Path.Combine(directory, "runtimes", "win-x64", "native", "coreclr.dll"), "");
        File.WriteAllText(Path.Combine(directory, "data", "RuntimeList.xml"), """
            <FileList TargetFrameworkIdentifier=".NETCoreApp" TargetFrameworkVersion="10.0" FrameworkName="Microsoft.NETCore.App" Name=".NET Runtime">
              <File Type="Managed" Path="runtimes/win-x64/lib/net10.0/System.Private.CoreLib.dll" AssemblyName="System.Private.CoreLib" AssemblyVersion="10.0.0.0" FileVersion="10.0.1626.57010" />
              <File Type="Native" Path="runtimes/win-x64/native/coreclr.dll" FileVersion="10.0.1626.57010" DropFromSingleFile="true" />
              <File Type="Resources" Path="runtimes/win-x64/lib/net10.0/missing.resources.dll" />
            </FileList>
            """);
        if (versionFile is not null)
            File.WriteAllText(Path.Combine(directory, "Microsoft.NETCore.App.versions.txt"), "70751fcf\n" + versionFile + "\n");
    }

    private static void WriteHostPack(string directory)
    {
        var native = Path.Combine(directory, "runtimes", "win-x64", "native");
        Directory.CreateDirectory(native);
        File.WriteAllText(Path.Combine(native, "apphost.exe"), "");
        File.WriteAllText(Path.Combine(native, "singlefilehost.exe"), "");
    }
}
