using Xunit;

namespace BlitzCS.CLI.Tests;

/// <summary>
/// FastText, FastExt and FastPointer are implemented by the BlitzCS runtime. Their 32-bit DLLs, when a mod
/// ships them, must neither pick the x86 target nor be packaged, and the runtime's commands bind instead.
/// </summary>
public sealed class RuntimeReplacedUserLibTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("blitzcs-replaced-userlib-").FullName;

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static (int Code, string Output, string Error) RunCli(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = CliApplication.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private string WriteRuntimeCatalog()
    {
        DotNetEmitter.Emit("""
            public delegate int FastCallback(int value);
            public static class FastRuntime
            {
                private static readonly System.Collections.Generic.Dictionary<int, System.IntPtr> Pointers = new();
                public static int Text_(int x, int y, string text, int alignX, int alignY, int encoding) { System.Console.WriteLine(text); return 0; }
                public static int FunctionPointer() => throw new System.NotSupportedException();
                public static int FunctionPointer__Followup(System.IntPtr target) { Pointers[Pointers.Count + 1] = target; return Pointers.Count; }
                public static int CallWith(int function, int value)
                {
                    var callback = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(Pointers[function], typeof(FastCallback));
                    return (int)callback.Method.Invoke(callback.Target, new object[] { value })!;
                }
                public static void Main() { }
            }
            """, Path.Combine(directory, "FastRuntime.dll"), "FastRuntime");
        return WriteFile("runtime.json", """
            {"functions":[
              {"name":"Text_","returnType":"Integer","parameters":["Integer","Integer","String","Integer","Integer","Integer"],"overridable":true,"assembly":"FastRuntime.dll","type":"FastRuntime","method":"Text_"},
              {"name":"FunctionPointer","returnType":"Integer","parameters":[],"overridable":true,"assembly":"FastRuntime.dll","type":"FastRuntime","method":"FunctionPointer"},
              {"name":"CallWith","returnType":"Integer","parameters":["Integer","Integer"],"overridable":true,"assembly":"FastRuntime.dll","type":"FastRuntime","method":"CallWith"}
            ]}
            """);
    }

    [Fact]
    public void A_shipped_32_bit_FastText_dll_neither_selects_x86_nor_enters_the_package()
    {
        var catalog = WriteRuntimeCatalog();
        File.WriteAllBytes(Path.Combine(directory, "FastText.dll"), GenericUserLibTests.NativePeFixtureBuilder.BuildX86MathDll("FastText.dll"));
        WriteFile("FastText.decls", ".lib \"FastText.dll\"\nText_%(x%,y%,text$,cx%,cy%,encoding%):\"Text_\"\nFontWidth_%():\"FontWidth_\"\n");
        var main = WriteFile("Main.bb", "Text_(0, 0, \"hello\", 0, 0, 1)\n");
        var output = Path.Combine(directory, "out", "Main.dll");

        var build = RunCli("build", main, "-o", output, "--externals", catalog);

        Assert.True(build.Code == 0, build.Error);
        Assert.DoesNotContain("windows-x86", build.Output);
        Assert.True(File.Exists(output));
        Assert.False(File.Exists(Path.Combine(directory, "out", "FastText.dll")));
    }

    [Fact]
    public void A_replaced_command_the_runtime_lacks_names_the_library_when_called()
    {
        var catalog = WriteRuntimeCatalog();
        WriteFile("FastText.decls", ".lib \"FastText.dll\"\nFontWidth_%():\"FontWidth_\"\n");
        var main = WriteFile("Main.bb", "Print FontWidth_()\n");

        var check = RunCli("check-semantics", main, "--externals", catalog);

        Assert.Contains("BlitzCS replaces 'FastText.dll' with runtime commands", check.Output + check.Error);
        Assert.Contains("FontWidth_", check.Output + check.Error);
    }

    [Fact]
    public void FunctionPointer_followed_by_Goto_binds_the_target_to_a_runtime_command()
    {
        var catalog = WriteRuntimeCatalog();
        var main = WriteFile("Main.bb", """
            fp = FunctionPointer()
            Goto skip
            Twice(0)
            .skip
            Print CallWith(fp, 21)

            Function Twice%(value%)
                Return value * 2
            End Function
            """);
        var output = Path.Combine(directory, "out", "Main.dll");

        var build = RunCli("build", main, "-o", output, "--externals", catalog);
        Assert.True(build.Code == 0, build.Error);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var originalOut = Console.Out;
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(0, InMemoryProgramRunner.RunAssembly(output, [], stderr));
        }
        finally { Console.SetOut(originalOut); }
        Assert.Equal("", stderr.ToString());
        Assert.Equal("42\n", stdout.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); } catch { }
    }
}
