using System.Runtime.Loader;
using BlitzCS.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace BlitzCS.Compiler.Tests;

public sealed class HostedCompilerTests
{
    [Fact]
    public void Hosted_end_unwinds_nested_calls_without_exiting_the_host()
    {
        var code = BasicCompiler.CompileHosted("""
            Global state% = 7
            FinishGame()
            state = 99
            Function FinishGame()
                End
            End Function
            """, "game.bb", null, out _);
        Assert.DoesNotContain("Environment.Exit", code);
        WithProgram(code, (program, run) =>
        {
            run(default);
            Assert.Equal(7, program.GetType("BB")!.GetField("state")!.GetValue(null));
        });
    }

    [Fact]
    public void Hosted_loops_notice_cancellation_after_entry_without_flip()
    {
        var code = BasicCompiler.CompileHosted("""
            Repeat
                <?cs global::BlitzProgram.Stop = new System.Threading.CancellationToken(true); ?>
            Forever
            """, "game.bb", null, out _);
        Assert.Contains("global::BlitzProgram.Stop.ThrowIfCancellationRequested()", code);
        WithProgram(code, (_, run) => Assert.Throws<OperationCanceledException>(() => run(default)));
    }

    public static int Shadowed() => 1;

    [Fact]
    public void Hosted_catalog_allows_game_helpers_to_shadow_defaults_only_in_hosted_mode()
    {
        var provider = new ExternalFunctionRegistry([new ExternalFunction("Shadowed", typeof(HostedCompilerTests).GetMethod(nameof(Shadowed))!)]);
        const string source = "Print Shadowed()\nFunction Shadowed%()\nReturn 2\nEnd Function";
        Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(source, "game.bb", provider));
        Assert.Contains("global::BB.@shadowed()", BasicCompiler.CompileHosted(source, "game.bb", provider, out _));
        Assert.Single(provider.Functions);
    }

    private static void WithProgram(string code, Action<System.Reflection.Assembly, Action<CancellationToken>> test)
    {
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Hosted", [CSharpSyntaxTree.ParseText(code)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        stream.Position = 0;
        var context = new AssemblyLoadContext("Hosted", true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            var run = assembly.GetType("BlitzProgram")!.GetMethod("Run")!.CreateDelegate<Action<CancellationToken>>();
            test(assembly, run);
        }
        finally { context.Unload(); }
    }
}
