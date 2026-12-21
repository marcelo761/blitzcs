using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Blitz3DCS.Runtime;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class ApplicationPackageTests
{
    private const string PublishOptIn = "BLITZCS_TEST_PUBLISH";

    [PublishFact]
    public async Task BuildWithoutOutputPublishesSelfContainedWindowsX64Application()
    {
        if (Environment.GetEnvironmentVariable(PublishOptIn) != "1") return;

        using var fixture = new PackageFixture();
        var result = await fixture.RunCli("build", fixture.SourcePath);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StandardError);

        // The default Windows package is one self-contained executable.
        var singleFilePackage = Path.Combine(fixture.WorkingDirectory, "dist", "hello");
        AssertPeX64Executable(Path.Combine(singleFilePackage, "hello.exe"), 3);
        Assert.False(Directory.Exists(Path.Combine(singleFilePackage, "runtime")));
        Assert.Equal(new[] { ".blitzcs-package", "hello.exe" },
            Directory.EnumerateFiles(singleFilePackage).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));

        var folderBuild = await fixture.RunCli("build", fixture.SourcePath, "-o", "folder/hello.exe", "--folder");
        Assert.Equal(0, folderBuild.ExitCode);
        Assert.Empty(folderBuild.StandardError);

        var package = Path.Combine(fixture.WorkingDirectory, "folder", "hello");
        var executable = Path.Combine(package, "hello.exe");
        Assert.True(File.Exists(executable), $"Expected package executable at {executable}");
        AssertPeX64Executable(executable, 3);
        var runtime = Path.Combine(package, "runtime");
        Assert.Equal(new[] { executable }, Directory.GetFiles(package));
        Assert.False(File.Exists(Path.Combine(runtime, "hello.exe")));
        var crossgenPacks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages",
            "microsoft.netcore.app.crossgen2.linux-x64");
        if (OperatingSystem.IsLinux() && Directory.Exists(crossgenPacks))
        {
            using var game = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(Path.Combine(runtime, "hello.dll")));
            Assert.NotNull(game.PEHeaders.CorHeader);
            Assert.NotEqual(0, game.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.Size);
        }
        Assert.True(File.Exists(Path.Combine(runtime, "coreclr.dll")), "Self-contained package must include coreclr.dll.");
        Assert.True(File.Exists(Path.Combine(runtime, "hostfxr.dll")), "Self-contained package must include hostfxr.dll.");

        using var runtimeConfig = JsonDocument.Parse(File.ReadAllText(Path.Combine(runtime, "hello.runtimeconfig.json")));
        var options = runtimeConfig.RootElement.GetProperty("runtimeOptions");
        Assert.True(options.TryGetProperty("includedFrameworks", out _), "Self-contained runtimeconfig must list included frameworks.");
        Assert.False(options.TryGetProperty("framework", out _), "Self-contained runtimeconfig must not require an installed shared framework.");

        var guiSource = Path.Combine(fixture.WorkingDirectory, "window.bb");
        await File.WriteAllTextAsync(guiSource, "Print 42\n");
        var guiBuild = await fixture.RunCli("build", guiSource, "--gui");
        Assert.Equal(0, guiBuild.ExitCode);
        var guiExecutable = Path.Combine(fixture.WorkingDirectory, "dist", "window", "window.exe");
        AssertPeX64Executable(guiExecutable, 2);
    }

    [PublishFact]
    public async Task BuildWithLinuxTargetPublishesLinuxX64Executable()
    {
        if (Environment.GetEnvironmentVariable(PublishOptIn) != "1") return;

        using var fixture = new PackageFixture();
        var result = await fixture.RunCli("build", fixture.SourcePath, "--target", "linux-x64");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StandardError);

        var executable = Path.Combine(fixture.WorkingDirectory, "dist", "hello", "hello");
        Assert.True(File.Exists(executable), $"Expected package executable at {executable}");
        AssertElfX64Executable(executable);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(executable)!, "libcoreclr.so")), "Self-contained Linux package must include libcoreclr.so.");
        if (OperatingSystem.IsLinux())
        {
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = fixture.WorkingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("42\n", NormalizeLineEndings(await stdout));
            Assert.Empty(await stderr);
        }
    }

    [WindowsExecutionFact]
    public async Task DefaultAndAssetPackagesRunConsoleFilesAndWindowsNativeAbi()
    {
        using var fixture = new PackageFixture();
        var defaultSource = Path.Combine(fixture.WorkingDirectory, "default.bb");
        await File.WriteAllTextAsync(defaultSource, "Print 42\n");

        // Exercise the no-flags default package before the explicit asset package.
        var defaultBuild = await fixture.RunCli("build", defaultSource);
        Assert.Equal(0, defaultBuild.ExitCode);
        var defaultExe = Path.Combine(fixture.WorkingDirectory, "dist", "default", "default.exe");
        var defaultRun = await fixture.RunWindowsExecutable(defaultExe, "");
        Assert.Equal(0, defaultRun.ExitCode);
        Assert.Equal("42\n", NormalizeLineEndings(defaultRun.StandardOutput));
        // The single-file EXE embeds the freshly compiled program, so a rebuild replaces it.
        var rebuild = await fixture.RunCli("build", defaultSource);
        Assert.Equal(0, rebuild.ExitCode);
        Assert.Equal("42\n", NormalizeLineEndings((await fixture.RunWindowsExecutable(defaultExe, "")).StandardOutput));
        var rebuiltExecutable = await File.ReadAllBytesAsync(defaultExe);

        await File.WriteAllTextAsync(defaultSource, "Print (\n");
        var failedRebuild = await fixture.RunCli("build", defaultSource);
        Assert.Equal(1, failedRebuild.ExitCode);
        Assert.Equal(rebuiltExecutable, await File.ReadAllBytesAsync(defaultExe));

        var assets = Path.Combine(fixture.WorkingDirectory, "assets");
        Directory.CreateDirectory(Path.Combine(assets, "data"));
        await File.WriteAllTextAsync(Path.Combine(assets, "data", "asset.txt"), "asset-value");
        var source = Path.Combine(fixture.WorkingDirectory, "probe.bb");
        await File.WriteAllTextAsync(source, "Print CS::WindowsPackageProbe.Run()\n" + "<?cs module\n" +
            "using System;\nusing System.IO;\nusing System.Runtime.InteropServices;\n" +
            "public static class WindowsPackageProbe {\n" +
            "  [DllImport(\"kernel32.dll\", ExactSpelling=true)] private static extern uint GetCurrentProcessId();\n" +
            "  public static string Run() {\n" +
            "    var input = Console.ReadLine() ?? \"<eof>\";\n" +
            "    var asset = File.ReadAllText(\"data/asset.txt\");\n" +
            "    File.WriteAllText(\"roundtrip.txt\", input + \"|\" + asset);\n" +
            "    var roundtrip = File.ReadAllText(\"roundtrip.txt\");\n" +
            "    return input + \"|\" + asset + \"|\" + roundtrip + \"|\" + GetCurrentProcessId();\n" +
            "  }\n}\n?>\n");

        var build = await fixture.RunCli("build", source, "--assets", assets);
        Assert.Equal(0, build.ExitCode);
        Assert.Empty(build.StandardError);

        var package = Path.Combine(fixture.WorkingDirectory, "dist", "probe");
        Assert.Equal("asset-value", await File.ReadAllTextAsync(Path.Combine(package, "data", "asset.txt")));
        var run = await fixture.RunWindowsExecutable(Path.Combine(package, "probe.exe"), "console-input");
        Assert.Equal(0, run.ExitCode);
        Assert.DoesNotContain("Unhandled Exception", run.StandardError, StringComparison.OrdinalIgnoreCase);
        var output = Assert.Single(run.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('\r');
        var fields = output.Split('|');
        Assert.Equal(new[] { "console-input", "asset-value", "console-input", "asset-value" }, fields[..4]);
        Assert.True(uint.TryParse(fields[4], out var processId) && processId > 0, $"Expected a nonzero kernel32 process id, got '{fields[4]}'.");
        Assert.Equal("console-input|asset-value", await File.ReadAllTextAsync(Path.Combine(package, "roundtrip.txt")));

        var catalog = Path.Combine(fixture.WorkingDirectory, "managed.json");
        var catalogDocument = new
        {
            functions = new[]
            {
                new
                {
                    name = "PackagedFileSize",
                    assembly = typeof(LegacyFiles).Assembly.Location,
                    type = typeof(LegacyFiles).FullName,
                    method = "FileSize",
                    parameters = new[] { "String" },
                    returnType = "Integer"
                }
            }
        };
        await File.WriteAllTextAsync(catalog, JsonSerializer.Serialize(catalogDocument));
        var managedSource = Path.Combine(fixture.WorkingDirectory, "managed.bb");
        await File.WriteAllTextAsync(managedSource, "Print PackagedFileSize(\"data/asset.txt\")\n");
        var managedBuild = await fixture.RunCli("build", managedSource, "--externals", catalog, "--assets", assets, "--folder");
        Assert.Equal(0, managedBuild.ExitCode);
        var managedPackage = Path.Combine(fixture.WorkingDirectory, "dist", "managed");
        Assert.True(File.Exists(Path.Combine(managedPackage, "runtime", "Blitz3DCS.Runtime.dll")), "The catalog's managed dependency must be included in the package.");
        var managedRun = await fixture.RunWindowsExecutable(Path.Combine(managedPackage, "managed.exe"), "");
        Assert.Equal(0, managedRun.ExitCode);
        Assert.Equal("11\n", NormalizeLineEndings(managedRun.StandardOutput));
    }

    [WindowsExecutionFact]
    public async Task SingleFilePackagesWithTheSameAssemblyNameCanShareAnAssetFolder()
    {
        using var fixture = new PackageFixture();
        var merged = Path.Combine(fixture.WorkingDirectory, "merged");
        var sharedRuntime = Directory.CreateDirectory(Path.Combine(merged, "runtime")).FullName;
        await File.WriteAllTextAsync(Path.Combine(sharedRuntime, "coreclr.dll"), "stale runtime");
        await File.WriteAllTextAsync(Path.Combine(merged, "mod.txt"), "shared assets");

        foreach (var label in new[] { "first", "second" })
        {
            await File.WriteAllTextAsync(fixture.SourcePath, $$"""
                Print CS::Probe.ReadAsset()
                <?cs module
                public static class Probe {
                    public static string ReadAsset() {
                        if (!string.IsNullOrEmpty(typeof(Probe).Assembly.Location))
                            throw new System.InvalidOperationException("Managed assembly was extracted.");
                        return "{{label}}|" + System.IO.File.ReadAllText("mod.txt");
                    }
                }
                ?>
                """);
            var package = Path.Combine(fixture.WorkingDirectory, label);
            var build = await fixture.RunCli("build", fixture.SourcePath, "-o", package, "--single-file");
            Assert.True(build.ExitCode == 0, build.StandardError);
            Assert.False(Directory.Exists(Path.Combine(package, "runtime")));
            Assert.Equal(new[] { ".blitzcs-package", "hello.exe" },
                Directory.EnumerateFiles(package).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
            File.Copy(Path.Combine(package, "hello.exe"), Path.Combine(merged, label + ".exe"));
        }

        foreach (var label in new[] { "first", "second", "first" })
        {
            var run = await fixture.RunWindowsExecutable(Path.Combine(merged, label + ".exe"), "");
            Assert.True(run.ExitCode == 0, run.StandardError);
            Assert.Equal($"{label}|shared assets\n", NormalizeLineEndings(run.StandardOutput));
        }
    }

    [WindowsExecutionFact]
    public async Task DirectPublisherBuildsTheSamePackagesAsTheSdk()
    {
        using var fixture = new PackageFixture();
        var assets = Path.Combine(fixture.WorkingDirectory, "assets");
        Directory.CreateDirectory(assets);
        await File.WriteAllTextAsync(Path.Combine(assets, "asset.txt"), "asset-value");
        // A managed catalog dependency exercises references, ReadyToRun of references and deps.json entries.
        var catalog = Path.Combine(fixture.WorkingDirectory, "managed.json");
        await File.WriteAllTextAsync(catalog, JsonSerializer.Serialize(new
        {
            functions = new[]
            {
                new
                {
                    name = "PackagedFileSize", assembly = typeof(LegacyFiles).Assembly.Location, type = typeof(LegacyFiles).FullName,
                    method = "FileSize", parameters = new[] { "String" }, returnType = "Integer"
                }
            }
        }));
        await File.WriteAllTextAsync(fixture.SourcePath, "Print PackagedFileSize(\"asset.txt\")\n");

        var packages = new Dictionary<string, string>();
        foreach (var publisher in new[] { "direct", "sdk" })
        foreach (var layout in new[] { "single", "folder" })
        {
            var output = Path.Combine(fixture.WorkingDirectory, publisher + "-" + layout);
            string[] arguments = ["build", fixture.SourcePath, "-o", output, "--externals", catalog, "--assets", assets];
            if (layout == "folder") arguments = [.. arguments, "--folder"];
            var build = await fixture.RunCli(new Dictionary<string, string> { ["BLITZCS_PUBLISHER"] = publisher }, arguments);
            Assert.True(build.ExitCode == 0, publisher + " " + layout + ": " + build.StandardError);
            Assert.Empty(build.StandardError);
            var run = await fixture.RunWindowsExecutable(Path.Combine(output, "hello.exe"), "");
            Assert.True(run.ExitCode == 0, run.StandardError);
            Assert.Equal("11\n", NormalizeLineEndings(run.StandardOutput));
            packages[publisher + "-" + layout] = output;
        }

        static string[] Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file)).Order(StringComparer.Ordinal).ToArray();
        static string Canonical(string jsonFile) => Canonicalize(JsonDocument.Parse(File.ReadAllText(jsonFile)).RootElement);

        Assert.Equal(Files(packages["sdk-folder"]), Files(packages["direct-folder"]));
        foreach (var json in new[] { "hello.deps.json", "hello.runtimeconfig.json" })
            Assert.Equal(Canonical(Path.Combine(packages["sdk-folder"], "runtime", json)),
                Canonical(Path.Combine(packages["direct-folder"], "runtime", json)));
        using (var reference = new System.Reflection.PortableExecutable.PEReader(
                   File.OpenRead(Path.Combine(packages["direct-folder"], "runtime", "Blitz3DCS.Runtime.dll"))))
            Assert.NotEqual(0, reference.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.Size); // ReadyToRun, as the SDK does.

        Assert.Equal(Files(packages["sdk-single"]), Files(packages["direct-single"]));
        var sdkBundle = ReadBundleManifest(Path.Combine(packages["sdk-single"], "hello.exe"));
        var directBundle = ReadBundleManifest(Path.Combine(packages["direct-single"], "hello.exe"));
        Assert.Equal(sdkBundle.Keys.Order(StringComparer.Ordinal), directBundle.Keys.Order(StringComparer.Ordinal));
        foreach (var (path, entry) in sdkBundle)
        {
            Assert.Equal(entry.Type, directBundle[path].Type);
            // Generated per build: the program and its manifest; everything else is copied or compiled the same way.
            if (path is not ("hello.dll" or "hello.deps.json")) Assert.True(entry.Size == directBundle[path].Size, path);
        }
        foreach (var layout in new[] { "single", "folder" })
            Assert.Equal(GuiSubsystem(Path.Combine(packages["sdk-" + layout], "hello.exe")),
                GuiSubsystem(Path.Combine(packages["direct-" + layout], "hello.exe")));
    }

    private static ushort GuiSubsystem(string executable)
    {
        var bytes = File.ReadAllBytes(executable);
        return BitConverter.ToUInt16(bytes, BitConverter.ToInt32(bytes, 0x3c) + 24 + 68);
    }

    private static string Canonicalize(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => JsonSerializer.Serialize(property.Name) + ":" + Canonicalize(property.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonicalize)) + "]",
        _ => element.GetRawText()
    };

    /// <summary>Reads a .NET single-file bundle's manifest (format 6): relative path to file type and size.</summary>
    private static Dictionary<string, (byte Type, long Size)> ReadBundleManifest(string executable)
    {
        byte[] signature = [0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
            0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae];
        var bytes = File.ReadAllBytes(executable);
        var marker = bytes.AsSpan().IndexOf(signature);
        Assert.True(marker > 8, "Executable is not a single-file bundle.");
        using var reader = new BinaryReader(new MemoryStream(bytes) { Position = BitConverter.ToInt64(bytes, marker - 8) });
        Assert.Equal(6u, reader.ReadUInt32());
        reader.ReadUInt32();
        var count = reader.ReadInt32();
        reader.ReadString(); // bundle id
        reader.ReadBytes(5 * sizeof(long)); // deps.json and runtimeconfig.json locations, flags
        var entries = new Dictionary<string, (byte Type, long Size)>();
        for (var i = 0; i < count; i++)
        {
            reader.ReadInt64();
            var size = reader.ReadInt64();
            reader.ReadInt64(); // compressed size
            var type = reader.ReadByte();
            entries.Add(reader.ReadString(), (type, size));
        }
        return entries;
    }

    [Fact]
    public void BuildRejectsBothPackageLayouts()
    {
        var errors = new StringWriter();
        var code = BlitzCS.CLI.CliApplication.Run(["build", "missing.bb", "--single-file", "--folder"], TextWriter.Null, errors);
        Assert.NotEqual(0, code);
        Assert.Contains("--folder", errors.ToString());
    }

    [Theory]
    [InlineData("osx-arm64")]
    [InlineData("windows-arm64")]
    public void BuildRejectsUnsupportedTargetWithoutCreatingOutput(string target)
    {
        var errors = new StringWriter();
        var code = BlitzCS.CLI.CliApplication.Run(["build", "missing.bb", "--target", target], TextWriter.Null, errors);

        Assert.Equal(2, code);
        Assert.Contains("--target expects linux-x64 or windows-x64", errors.ToString());
    }

    private static void AssertPeX64Executable(string path, ushort expectedSubsystem)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal((byte)'M', bytes[0]);
        Assert.Equal((byte)'Z', bytes[1]);
        var peOffset = BitConverter.ToInt32(bytes, 0x3c);
        Assert.Equal(0x00004550, BitConverter.ToInt32(bytes, peOffset));
        Assert.Equal((ushort)0x8664, BitConverter.ToUInt16(bytes, peOffset + 4));
        Assert.Equal(expectedSubsystem, BitConverter.ToUInt16(bytes, peOffset + 24 + 68));
    }

    private static void AssertElfX64Executable(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0x7f, (byte)'E', (byte)'L', (byte)'F' }, bytes[..4]);
        Assert.Equal((byte)2, bytes[4]); // ELFCLASS64
        Assert.Equal((ushort)62, BitConverter.ToUInt16(bytes, 18)); // EM_X86_64
        if (!OperatingSystem.IsWindows())
            Assert.NotEqual((UnixFileMode)0, File.GetUnixFileMode(path) & UnixFileMode.UserExecute);
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);

    private sealed class PackageFixture : IDisposable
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

    [Fact]
    public void PublisherPropertyGroupIncludesPerformanceAndRuntimeFlags()
    {
        var group = ApplicationPublisher.CreatePropertyGroup("game", false);
        Assert.Equal("true", group.Element("PublishReadyToRun")?.Value);
        Assert.Equal("true", group.Element("TieredPGO")?.Value);
        Assert.Equal("true", group.Element("InvariantGlobalization")?.Value);
        Assert.Equal("true", group.Element("ConcurrentGarbageCollection")?.Value);
        Assert.Equal("false", group.Element("ServerGarbageCollection")?.Value);
        Assert.Equal("true", group.Element("SelfContained")?.Value);
        Assert.Equal("false", group.Element("PublishTrimmed")?.Value);
        Assert.Equal("false", group.Element("PublishSingleFile")?.Value);
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class PublishFactAttribute : FactAttribute
    {
        public PublishFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(PublishOptIn) != "1")
                Skip = $"Set {PublishOptIn}=1 to run this publish integration test.";
        }
    }

    private sealed class WindowsExecutionFactAttribute : FactAttribute
    {
        public WindowsExecutionFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(PublishOptIn) != "1" ||
                (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("BLITZCS_TEST_WINE") != "1"))
                Skip = $"Set {PublishOptIn}=1 on Windows or run scripts/wine/verify-application-package.sh.";
        }
    }
}
