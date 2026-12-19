using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Text;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class GenericUserLibTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("blitzcs-generic-userlib-").FullName;

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string WriteBytes(string relativePath, byte[] bytes)
    {
        var path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static (int Code, string Output, string Error) RunCliInProcess(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = CliApplication.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunCliOutOfProcess(string workingDirectory, params string[] args)
    {
        var cliAssembly = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "BlitzCS.CLI.dll");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(cliAssembly);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        return (process.ExitCode, await stdout, await stderr);
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunExecutable(string exePath, string workingDirectory)
    {
        var start = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return (process.ExitCode, await stdout, await stderr);
    }

    [Fact]
    public void AutoDiscoversDeclsInProgramAndUserlibsFoldersAndPrefersDllBesideDecls()
    {
        var rootDll = NativePeFixtureBuilder.BuildX64MathDll("mymath.dll", includeMulAdd: false);
        var userlibsDll = NativePeFixtureBuilder.BuildX64MathDll("mymath.dll", includeMulAdd: true);
        WriteBytes("mymath.dll", rootDll);
        WriteBytes("userlibs/mymath.dll", userlibsDll);
        WriteFile("userlibs/mymath.decls", ".lib \"mymath.dll\"\nAddInts%(a%, b%)\nMulAdd%(a%, b%, c%)\n");
        var main = WriteFile("Main.bb", "Print AddInts(19, 23)\nPrint MulAdd(4, 5, 3)\n");

        var result = RunCliInProcess("audit-dependencies", main);

        Assert.True(result.Code == 0, result.Error + Environment.NewLine + result.Output);
        Assert.DoesNotContain("missing", result.Output, StringComparison.OrdinalIgnoreCase);

        // Verify UserLibResolver resolved the DLL inside userlibs/ (beside the .decls file) rather than program root.
        var decls = UserLibResolver.ParseDeclsFile(Path.Combine(directory, "userlibs", "mymath.decls"), directory, directory, isAutoDiscovered: true);
        Assert.Equal(Path.GetFullPath(Path.Combine(directory, "userlibs", "mymath.dll")), Path.GetFullPath(decls[0].LibraryPath));
    }

    [Fact]
    public void AutoSelectsWin32WithNoticeWhenAllNativeUserLibDllsAre32Bit()
    {
        WriteBytes("userlibs/mymath32.dll", NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        WriteFile("userlibs/mymath32.decls", ".lib \"mymath32.dll\"\nAddInts%(a%, b%)\nMulAdd%(a%, b%, c%)\n");
        var main = WriteFile("Main.bb", "Print AddInts(19, 23)\nPrint MulAdd(4, 5, 3)\n");
        var outDll = Path.Combine(directory, "out", "Main.dll");

        var result = RunCliInProcess("build", main, "-o", outDll);

        Assert.True(result.Code == 0, result.Error);
        Assert.Contains("Win32", result.Output);
        Assert.Contains("windows-x86", result.Output);
        Assert.Contains("mymath32.dll", result.Output);
        Assert.True(File.Exists(outDll));
        Assert.True(File.Exists(Path.Combine(directory, "out", "mymath32.dll")));
        Assert.False(File.Exists(Path.Combine(directory, "out", "mymath32.dll.bcx")));
    }

    [Fact]
    public void RejectsMixed32BitAnd64BitUserLibArchitecturesClearly()
    {
        WriteBytes("mymath64.dll", NativePeFixtureBuilder.BuildX64MathDll("mymath64.dll"));
        WriteFile("mymath64.decls", ".lib \"mymath64.dll\"\nAddInts64%(a%, b%) : \"AddInts\"\n");
        WriteBytes("userlibs/mymath32.dll", NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        WriteFile("userlibs/mymath32.decls", ".lib \"mymath32.dll\"\nAddInts32%(a%, b%) : \"AddInts\"\n");
        var main = WriteFile("Main.bb", "Print AddInts64(1, 2)\n");

        var result = RunCliInProcess("check-semantics", main);

        Assert.Equal(1, result.Code);
        Assert.Contains("Conflicting userlib architectures", result.Error);
        Assert.Contains("mymath32.dll", result.Error);
        Assert.Contains("mymath64.dll", result.Error);
    }

    [Fact]
    public void AcceptsExplicitX64TargetWhenAnUnused32BitUserLibIsPresent()
    {
        // Games ship legacy x86 DLLs next to Main.bb; only calling one of their commands is an error.
        WriteBytes("mymath32.dll", NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        WriteFile("mymath32.decls", ".lib \"mymath32.dll\"\nAddInts%(a%, b%)\n");
        var main = WriteFile("Main.bb", "x = 1 + 2\n");

        var result = RunCliInProcess("check-semantics", main, "--target", "windows-x64");

        Assert.True(result.Code == 0, result.Error);
    }

    [Fact]
    public void RejectsExplicitX64TargetWhenStandalone32BitUserLibIsPresent()
    {
        WriteBytes("mymath32.dll", NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        WriteFile("mymath32.decls", ".lib \"mymath32.dll\"\nAddInts%(a%, b%)\n");
        var main = WriteFile("Main.bb", "Print AddInts(1, 2)\n");
        var outDll = Path.Combine(directory, "out", "Main.dll");

        var result = RunCliInProcess("build", main, "-o", outDll, "--target", "windows-x64");

        Assert.Equal(1, result.Code);
        Assert.Contains("32-bit PE32 x86", result.Error);
        Assert.Contains("windows-x86", result.Error);
        Assert.False(File.Exists(outDll));
    }

    [Fact]
    public void MissingDllForAutoDiscoveredDeclsFailsOnlyWhenCalled()
    {
        WriteFile("unused.decls", ".lib \"absent.dll\"\nMissingCall%(x%)\n");
        var cleanMain = WriteFile("Clean.bb", "Print 99\n");
        var cleanOut = Path.Combine(directory, "clean", "Clean.dll");
        var cleanResult = RunCliInProcess("build", cleanMain, "-o", cleanOut);
        Assert.True(cleanResult.Code == 0, cleanResult.Error);
        Assert.True(File.Exists(cleanOut));

        var badMain = WriteFile("Bad.bb", "Print MissingCall(1)\n");
        var badOut = Path.Combine(directory, "bad", "Bad.dll");
        var badResult = RunCliInProcess("build", badMain, "-o", badOut);
        Assert.Equal(1, badResult.Code);
        Assert.Contains("absent.dll", badResult.Error);
        Assert.False(File.Exists(badOut));
    }

    [Fact]
    public void CatalogOverridableFunctionCanBeShadowedByBasicFunction()
    {
        DotNetEmitter.Emit(
            "public static class Helper { public static int Echo(int x) => x * 10; public static void Main() {} }",
            Path.Combine(directory, "Helper.dll"), "Helper");
        var catalog = WriteFile("catalog.json", """
            {"functions":[{"name":"Echo","returnType":"Integer","parameters":["Integer"],"overridable":true,"assembly":"Helper.dll","type":"Helper","method":"Echo"}]}
            """);
        var main = WriteFile("Main.bb", """
            Print Echo(4)
            Function Echo%(x%)
                Return x + 1
            End Function
            """);
        var outDll = Path.Combine(directory, "out", "Main.dll");

        var build = RunCliInProcess("build", main, "-o", outDll, "--externals", catalog);
        Assert.True(build.Code == 0, build.Error);
        var sem = RunCliInProcess("check-semantics", main, "--externals", catalog);
        Assert.True(sem.Code == 0, sem.Error);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var originalOut = Console.Out;
        try
        {
            Console.SetOut(stdout);
            var runExit = InMemoryProgramRunner.RunAssembly(outDll, [], stderr);
            Assert.Equal(0, runExit);
            Assert.Equal("", stderr.ToString());
            Assert.Equal("5\n", stdout.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [WindowsOnlyFact]
    public async Task BuildWithoutExternalsOrTargetPackagesAndRunsX64UserLibOnWindows()
    {
        WriteBytes("mymath64.dll", NativePeFixtureBuilder.BuildX64MathDll("mymath64.dll"));
        WriteFile("mymath64.decls", ".lib \"mymath64.dll\"\nAddInts%(a%, b%)\nMulAdd%(a%, b%, c%)\n");
        var main = WriteFile("Main.bb", "Print AddInts(19, 23)\nPrint MulAdd(4, 5, 3)\n");

        var build = await RunCliOutOfProcess(directory, "build", main);
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");

        // The default single-file package carries the userlib inside the executable.
        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        Assert.True(File.Exists(exePath), $"Expected packaged executable at {exePath}");
        Assert.False(Directory.Exists(Path.Combine(packageDir, "runtime")));
        Assert.Equal(BinaryModuleFormat.Pe32PlusX64, TargetCapabilities.InspectBinary(exePath).Format);

        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("42\n23\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [WindowsOnlyFact]
    public async Task BuildWithoutExternalsOrTargetAutoSelectsX86PackagesAndRunsX86UserLibOnWindows()
    {
        WriteBytes("userlibs/mymath32.dll", NativePeFixtureBuilder.BuildX86MathDll("mymath32.dll"));
        WriteFile("userlibs/mymath32.decls", ".lib \"mymath32.dll\"\nAddInts%(a%, b%)\nMulAdd%(a%, b%, c%)\n");
        var main = WriteFile("Main.bb", "Print AddInts(19, 23)\nPrint MulAdd(4, 5, 3)\n");

        var build = await RunCliOutOfProcess(directory, "build", main, "--folder");
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");
        Assert.Contains("Win32", build.Output);
        Assert.Contains("windows-x86", build.Output);

        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        var copiedDll = Path.Combine(packageDir, "runtime", "mymath32.dll");
        Assert.True(File.Exists(exePath), $"Expected packaged executable at {exePath}");
        Assert.True(File.Exists(copiedDll), $"Expected packaged native DLL at {copiedDll}");
        Assert.Equal(BinaryModuleFormat.Pe32X86, TargetCapabilities.InspectBinary(exePath).Format);

        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("42\n23\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [WindowsOnlyFact]
    public async Task DirectNativeUserLibMarshalsTypeAndBankPointersOnX64()
    {
        WriteBytes("ptr64.dll", NativePeFixtureBuilder.BuildX64MathDll("ptr64.dll"));
        WriteFile("ptr64.decls", ".lib \"ptr64.dll\"\nMutatePair%(pair*)\n");
        var legacyRuntimeAsm = typeof(BlitzCS.LegacyRuntime.LegacyBanks).Assembly.Location.Replace("\\", "\\\\");
        var bankCatalog = WriteFile("banks.json", $$"""
            {
              "functions": [
                { "name": "CreateBank", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "CreateBank", "parameters": ["Integer"], "defaults": [0], "returnType": "Integer" },
                { "name": "PokeInt", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "PokeInt", "parameters": ["Integer", "Integer", "Integer"], "returnType": "Void" },
                { "name": "PeekInt", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "PeekInt", "parameters": ["Integer", "Integer"], "returnType": "Integer" }
              ]
            }
            """);
        var main = WriteFile("Main.bb", """
            Type Pair
                Field a%, b%
            End Type
            p.Pair = New Pair
            p\a = 6
            p\b = 7
            Print MutatePair(p)
            Print p\a
            Print p\b
            bank% = CreateBank(8)
            PokeInt bank, 0, 5
            PokeInt bank, 4, 9
            Print MutatePair(bank)
            Print PeekInt(bank, 0)
            Print PeekInt(bank, 4)
            """);

        var build = await RunCliOutOfProcess(directory, "build", main, "--externals", bankCatalog);
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");

        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("13\n13\n42\n14\n14\n45\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [WindowsOnlyFact]
    public async Task DirectNativeUserLibMarshalsTypeAndBankPointersOnX86()
    {
        WriteBytes("userlibs/ptr32.dll", NativePeFixtureBuilder.BuildX86MathDll("ptr32.dll"));
        WriteFile("userlibs/ptr32.decls", ".lib \"ptr32.dll\"\nMutatePair%(pair*)\n");
        var legacyRuntimeAsm = typeof(BlitzCS.LegacyRuntime.LegacyBanks).Assembly.Location.Replace("\\", "\\\\");
        var bankCatalog = WriteFile("banks.json", $$"""
            {
              "functions": [
                { "name": "CreateBank", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "CreateBank", "parameters": ["Integer"], "defaults": [0], "returnType": "Integer" },
                { "name": "PokeInt", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "PokeInt", "parameters": ["Integer", "Integer", "Integer"], "returnType": "Void" },
                { "name": "PeekInt", "assembly": "{{legacyRuntimeAsm}}", "type": "BlitzCS.LegacyRuntime.LegacyBanks", "method": "PeekInt", "parameters": ["Integer", "Integer"], "returnType": "Integer" }
              ]
            }
            """);
        var main = WriteFile("Main.bb", """
            Type Pair
                Field a%, b%
            End Type
            p.Pair = New Pair
            p\a = 6
            p\b = 7
            Print MutatePair(p)
            Print p\a
            Print p\b
            bank% = CreateBank(8)
            PokeInt bank, 0, 5
            PokeInt bank, 4, 9
            Print MutatePair(bank)
            Print PeekInt(bank, 0)
            Print PeekInt(bank, 4)
            """);

        var build = await RunCliOutOfProcess(directory, "build", main, "--externals", bankCatalog);
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");
        Assert.Contains("Win32", build.Output);

        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("13\n13\n42\n14\n14\n45\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [WindowsOnlyFact]
    public async Task GenericX86CallSiteTrampolineEnablesReturnAddressScanningUserlibWithoutWhitelist()
    {
        WriteBytes("scanner32.dll", NativePeFixtureBuilder.BuildX86ScannerDll("scanner32.dll"));
        WriteFile("scanner32.decls", ".lib \"scanner32.dll\"\nScanNextCall%()\nInvokeWithInt%(fn%, arg%)\nAddPair%(a%, b%)\n");
        var main = WriteFile("Main.bb", """
            Function Compute%(x% = 0)
                Return x * 3 + 7
            End Function

            fp% = ScanNextCall()
            Goto skip1
            Compute()
            .skip1
            Print InvokeWithInt(fp, 15)
            """);

        var build = await RunCliOutOfProcess(directory, "build", main);
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");
        Assert.Contains("Win32", build.Output);

        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("52\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [WindowsOnlyFact]
    public async Task GenericX86CallSiteTrampolinePreservesNormalReturnValueAndSkipsSkippedCall()
    {
        WriteBytes("scanner32.dll", NativePeFixtureBuilder.BuildX86ScannerDll("scanner32.dll"));
        WriteFile("scanner32.decls", ".lib \"scanner32.dll\"\nScanNextCall%()\nInvokeWithInt%(fn%, arg%)\nAddPair%(a%, b%)\n");
        var main = WriteFile("Main.bb", """
            Global RanSkipped% = 0

            Function ShouldNotRun%()
                RanSkipped = 1
                Return 999
            End Function

            sum% = AddPair(19, 23)
            Goto skip1
            ShouldNotRun()
            .skip1
            Print sum
            Print RanSkipped
            """);

        var build = await RunCliOutOfProcess(directory, "build", main);
        Assert.True(build.ExitCode == 0, $"build failed:{Environment.NewLine}{build.Error}{Environment.NewLine}{build.Output}");

        var packageDir = Path.Combine(directory, "dist", "Main");
        var exePath = Path.Combine(packageDir, "Main.exe");
        var run = await RunExecutable(exePath, packageDir);
        Assert.True(run.ExitCode == 0, $"Main.exe failed ({run.ExitCode}):{Environment.NewLine}{run.Error}");
        Assert.Equal("42\n0\n", run.Output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }

    private sealed class WindowsOnlyFactAttribute : FactAttribute
    {
        public WindowsOnlyFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
                Skip = "Native PE Windows userlib execution requires Windows.";
        }
    }

    internal static class NativePeFixtureBuilder
    {
        private const uint TextRva = 0x1000;
        private const uint EdataRva = 0x2000;
        private const uint FileHeaderOffset = 0x80;

        public static byte[] BuildX86MathDll(string dllName)
        {
            var code = new byte[0x80];
            // 0x00: DllMain (stdcall, 3 args -> ret 12): mov eax, 1; ret 12
            byte[] dllMain = [0xB8, 0x01, 0x00, 0x00, 0x00, 0xC2, 0x0C, 0x00];
            // 0x10: AddInts (stdcall, 2 args -> ret 8): mov eax, [esp+4]; add eax, [esp+8]; ret 8
            byte[] addInts = [0x8B, 0x44, 0x24, 0x04, 0x03, 0x44, 0x24, 0x08, 0xC2, 0x08, 0x00];
            // 0x20: MulAdd (stdcall, 3 args -> ret 12): mov eax, [esp+4]; imul eax, [esp+8]; add eax, [esp+12]; ret 12
            byte[] mulAdd = [0x8B, 0x44, 0x24, 0x04, 0x0F, 0xAF, 0x44, 0x24, 0x08, 0x03, 0x44, 0x24, 0x0C, 0xC2, 0x0C, 0x00];
            // 0x40: MutatePair (stdcall, 1 ptr arg -> ret 4): [ptr] = a+b, [ptr+4] = a*b, return a+b
            byte[] mutatePair = [0x8B, 0x4C, 0x24, 0x04, 0x8B, 0x01, 0x8B, 0x51, 0x04, 0x01, 0xD0, 0x89, 0x01, 0x29, 0xD0, 0x0F, 0xAF, 0xC2, 0x89, 0x41, 0x04, 0x8B, 0x01, 0xC2, 0x04, 0x00];
            dllMain.CopyTo(code, 0x00);
            addInts.CopyTo(code, 0x10);
            mulAdd.CopyTo(code, 0x20);
            mutatePair.CopyTo(code, 0x40);

            return BuildPe(is64Bit: false, dllName, code, [("AddInts", 0x10u), ("MutatePair", 0x40u), ("_MulAdd@12", 0x20u)]);
        }

        public static byte[] BuildX86ScannerDll(string dllName)
        {
            var code = new byte[0x80];
            // 0x00: DllMain (stdcall, 3 args -> ret 12): mov eax, 1; ret 12
            byte[] dllMain = [0xB8, 0x01, 0x00, 0x00, 0x00, 0xC2, 0x0C, 0x00];
            // 0x10: ScanNextCall (stdcall, 0 args): inspect caller [esp] for JMP rel32 (E9) + CALL rel32 (E8) -> target addr
            byte[] scanNextCall =
            [
                0x8B, 0x04, 0x24,       // mov eax, [esp]
                0x80, 0x38, 0xE9,       // cmp byte ptr [eax], 0xE9
                0x75, 0x0E,             // jne fail
                0x80, 0x78, 0x05, 0xE8, // cmp byte ptr [eax+5], 0xE8
                0x75, 0x08,             // jne fail
                0x8B, 0x50, 0x06,       // mov edx, [eax+6]
                0x8D, 0x44, 0x10, 0x0A, // lea eax, [eax+edx+10]
                0xC3,                   // ret
                0x31, 0xC0,             // xor eax, eax
                0xC3                    // ret
            ];
            // 0x30: InvokeWithInt (stdcall, 2 args fn, arg -> ret 8): push arg; call fn; ret 8
            byte[] invokeWithInt = [0xFF, 0x74, 0x24, 0x08, 0xFF, 0x54, 0x24, 0x08, 0xC2, 0x08, 0x00];
            // 0x40: AddPair (stdcall, 2 args -> ret 8): mov eax, [esp+4]; add eax, [esp+8]; ret 8
            byte[] addPair = [0x8B, 0x44, 0x24, 0x04, 0x03, 0x44, 0x24, 0x08, 0xC2, 0x08, 0x00];
            dllMain.CopyTo(code, 0x00);
            scanNextCall.CopyTo(code, 0x10);
            invokeWithInt.CopyTo(code, 0x30);
            addPair.CopyTo(code, 0x40);

            return BuildPe(is64Bit: false, dllName, code, [("AddPair", 0x40u), ("InvokeWithInt", 0x30u), ("ScanNextCall", 0x10u)]);
        }

        public static byte[] BuildX64MathDll(string dllName, bool includeMulAdd = true)
        {
            var code = new byte[0x80];
            // 0x00: DllMain: mov eax, 1; ret
            byte[] dllMain = [0xB8, 0x01, 0x00, 0x00, 0x00, 0xC3];
            // 0x10: AddInts(ecx, edx): mov eax, ecx; add eax, edx; ret
            byte[] addInts = [0x89, 0xC8, 0x01, 0xD0, 0xC3];
            // 0x20: MulAdd(ecx, edx, r8d): mov eax, ecx; imul eax, edx; add eax, r8d; ret
            byte[] mulAdd = [0x89, 0xC8, 0x0F, 0xAF, 0xC2, 0x44, 0x01, 0xC0, 0xC3];
            // 0x40: MutatePair(rcx): [rcx] = a+b, [rcx+4] = a*b, return a+b
            byte[] mutatePair = [0x8B, 0x01, 0x8B, 0x51, 0x04, 0x01, 0xD0, 0x89, 0x01, 0x29, 0xD0, 0x0F, 0xAF, 0xC2, 0x89, 0x41, 0x04, 0x8B, 0x01, 0xC3];
            dllMain.CopyTo(code, 0x00);
            addInts.CopyTo(code, 0x10);
            mulAdd.CopyTo(code, 0x20);
            mutatePair.CopyTo(code, 0x40);

            var exports = includeMulAdd
                ? new (string Name, uint CodeOffset)[] { ("AddInts", 0x10u), ("MulAdd", 0x20u), ("MutatePair", 0x40u) }
                : [("AddInts", 0x10u)];
            return BuildPe(is64Bit: true, dllName, code, exports);
        }

        private static byte[] BuildPe(bool is64Bit, string dllName, byte[] code, (string Name, uint CodeOffset)[] exports)
        {
            var edata = BuildExports(dllName, exports);
            const uint headerSize = 0x400;
            const uint textRaw = 0x400;
            const uint edataRaw = 0x600;
            const uint totalSize = 0x800;

            var file = new byte[totalSize];
            file[0] = (byte)'M';
            file[1] = (byte)'Z';
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x3C), FileHeaderOffset);

            var pe = (int)FileHeaderOffset;
            Encoding.ASCII.GetBytes("PE\0\0").CopyTo(file, pe);
            var coff = pe + 4;
            ushort optSize = is64Bit ? (ushort)240 : (ushort)224;
            W16(file, coff + 0, is64Bit ? (ushort)0x8664 : (ushort)0x014C);
            W16(file, coff + 2, 2); // .text, .edata
            W16(file, coff + 16, optSize);
            W16(file, coff + 18, is64Bit ? (ushort)0x2022 : (ushort)0x2102);

            var opt = coff + 20;
            W16(file, opt + 0, is64Bit ? (ushort)0x020B : (ushort)0x010B);
            file[opt + 2] = 14;
            W32(file, opt + 4, 0x200); // SizeOfCode
            W32(file, opt + 16, TextRva); // AddressOfEntryPoint -> DllMain at .text+0
            W32(file, opt + 20, TextRva); // BaseOfCode
            if (is64Bit)
            {
                W64(file, opt + 24, 0x0000000180000000UL);
            }
            else
            {
                W32(file, opt + 24, EdataRva); // BaseOfData
                W32(file, opt + 28, 0x10000000u);
            }
            W32(file, opt + 32, 0x1000); // SectionAlignment
            W32(file, opt + 36, 0x0200); // FileAlignment
            W16(file, opt + 40, 6);
            W16(file, opt + 48, 6);
            W32(file, opt + 56, 0x3000); // SizeOfImage
            W32(file, opt + 60, headerSize);
            W16(file, opt + 68, 2); // WINDOWS_GUI
            W16(file, opt + 70, 0x0100); // NX_COMPAT
            if (is64Bit)
            {
                W64(file, opt + 72, 0x100000);
                W64(file, opt + 80, 0x1000);
                W64(file, opt + 88, 0x100000);
                W64(file, opt + 96, 0x1000);
                W32(file, opt + 108, 16);
                W32(file, opt + 112, EdataRva);
                W32(file, opt + 116, (uint)edata.Length);
            }
            else
            {
                W32(file, opt + 72, 0x100000);
                W32(file, opt + 76, 0x1000);
                W32(file, opt + 80, 0x100000);
                W32(file, opt + 84, 0x1000);
                W32(file, opt + 92, 16);
                W32(file, opt + 96, EdataRva);
                W32(file, opt + 100, (uint)edata.Length);
            }

            var sh = opt + optSize;
            WriteSectionHeader(file, sh, ".text", (uint)code.Length, TextRva, 0x200, textRaw, 0x60000020);
            WriteSectionHeader(file, sh + 40, ".edata", (uint)edata.Length, EdataRva, 0x200, edataRaw, 0x40000040);

            code.CopyTo(file, (int)textRaw);
            edata.CopyTo(file, (int)edataRaw);
            return file;
        }

        private static byte[] BuildExports(string dllName, (string Name, uint CodeOffset)[] exports)
        {
            var sorted = exports.OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
            var buf = new byte[0x200];
            var n = sorted.Length;
            uint fnTable = 40;
            uint nameTable = fnTable + (uint)n * 4;
            uint ordinalTable = nameTable + (uint)n * 4;
            int cursor = (int)(ordinalTable + (uint)n * 2);

            uint dllNameRva = EdataRva + (uint)cursor;
            Encoding.ASCII.GetBytes(dllName + "\0").CopyTo(buf, cursor);
            cursor += dllName.Length + 1;

            W32(buf, 12, dllNameRva);
            W32(buf, 16, 1);
            W32(buf, 20, (uint)n);
            W32(buf, 24, (uint)n);
            W32(buf, 28, EdataRva + fnTable);
            W32(buf, 32, EdataRva + nameTable);
            W32(buf, 36, EdataRva + ordinalTable);

            for (var i = 0; i < n; i++)
            {
                W32(buf, (int)fnTable + i * 4, TextRva + sorted[i].CodeOffset);
                uint entryNameRva = EdataRva + (uint)cursor;
                Encoding.ASCII.GetBytes(sorted[i].Name + "\0").CopyTo(buf, cursor);
                cursor += sorted[i].Name.Length + 1;
                W32(buf, (int)nameTable + i * 4, entryNameRva);
                W16(buf, (int)ordinalTable + i * 2, (ushort)i);
            }

            return buf;
        }

        private static void WriteSectionHeader(byte[] file, int offset, string name, uint virtualSize, uint virtualAddress, uint rawSize, uint rawPtr, uint characteristics)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(file, offset);
            W32(file, offset + 8, virtualSize);
            W32(file, offset + 12, virtualAddress);
            W32(file, offset + 16, rawSize);
            W32(file, offset + 20, rawPtr);
            W32(file, offset + 36, characteristics);
        }

        private static void W16(byte[] buf, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(offset, 2), value);
        private static void W32(byte[] buf, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset, 4), value);
        private static void W64(byte[] buf, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(offset, 8), value);
    }
}
