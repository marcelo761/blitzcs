using System.Runtime.Loader;
using BlitzCS.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace BlitzCS.Compiler.Tests;

public sealed class GotoGosubCompilerTests
{
    [Fact]
    public void SupportsForwardBackwardAndFunctionScopedGotoLabels()
    {
        var source = """
            Global trace$ = ""
            Goto skip1
            trace = trace + "bad|"
            .skip1
            trace = trace + "ok1|"
            Local i% = 0
            .loopStart
            i = i + 1
            If i < 3 Then Goto loopStart
            trace = trace + "loop=" + i + "|"
            trace = trace + F1(5) + "|" + F2(2)

            Function F1$(n%)
                Local res$ = ""
                If n > 0 Then Goto skip1
                res = "zero"
                Goto done
            .skip1
                res = "pos=" + n
            .done
                Return res
            End Function

            Function F2$(n%)
                Local sum% = 0
                For j% = 1 To 5
                    If j = n Then Goto skip1
                    sum = sum + j
                Next
            .skip1
                Return "s=" + sum
            End Function
            """;

        var program = CompileAndLoad(source, out var context);
        try
        {
            program.GetType("BlitzProgram")!.GetMethod("Main", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.Invoke(null, null);
            var trace = (string)program.GetType("BB")!.GetField("trace")!.GetValue(null)!;
            Assert.Equal("ok1|loop=3|pos=5|s=1", trace);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void SupportsJumpingIntoAndOutOfNestedControlFlowAndSelect()
    {
        var source = """
            Global out$ = ""
            Goto intoIf
            If 0 Then
                .intoIf
                out = out + "A"
            End If
            Select 2
                Case 1
                    out = out + "X"
                Case 2
                    Goto leftSelect
                Default
                    out = out + "Y"
            End Select
            out = out + "Z"
            .leftSelect
            For k% = 1 To 2
                While 1
                    Goto escapedLoop
                Wend
            Next
            out = out + "W"
            .escapedLoop
            out = out + "B"
            """;

        var program = CompileAndLoad(source, out var context);
        try
        {
            program.GetType("BlitzProgram")!.GetMethod("Main", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.Invoke(null, null);
            Assert.Equal("AB", program.GetType("BB")!.GetField("out")!.GetValue(null));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void SupportsNestedAndRecursiveGosubInsideLoopsAndSharedDataLabels()
    {
        var source = """
            Global log$ = ""
            Data 10, 20
            .target
            Data 30

            Restore Target
            Local v% = 0
            Read v
            log = log + "d=" + v + "|"

            For i% = 1 To 2
                Gosub outerSub
            Next
            Local depth% = 3
            Gosub recurse
            End

            .outerSub
            log = log + "O("
            Gosub innerSub
            log = log + ")|"
            Return

            .innerSub
            log = log + "I"
            Return

            .recurse
            log = log + depth
            depth = depth - 1
            If depth > 0 Then Gosub recurse
            Return
            """;

        var program = CompileAndLoad(source, out var context);
        try
        {
            program.GetType("BlitzProgram")!.GetMethod("Main", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.Invoke(null, null);
            Assert.Equal("d=30|O(I)|O(I)|321", program.GetType("BB")!.GetField("log")!.GetValue(null));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void UnmatchedMainReturnThrowsInvalidOperation()
    {
        var source = """
            If 1 Then Return
            """;

        var program = CompileAndLoad(source, out var context);
        try
        {
            var entry = program.GetType("BlitzProgram")!.GetMethod("Main", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
            var ex = Assert.Throws<System.Reflection.TargetInvocationException>(() => entry.Invoke(null, null));
            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("Return without Gosub", ex.InnerException!.Message);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void HostedGotoLoopObservesCancellationToken()
    {
        var code = BasicCompiler.CompileHosted("""
            .spin
            <?cs global::BlitzProgram.Stop = new System.Threading.CancellationToken(true); ?>
            Goto spin
            """, "hosted-goto.bb", null, out _);

        Assert.Contains("global::BlitzProgram.Stop.ThrowIfCancellationRequested()", code);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("HostedGoto", [CSharpSyntaxTree.ParseText(code)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        stream.Position = 0;
        var context = new AssemblyLoadContext("HostedGoto", true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            var run = assembly.GetType("BlitzProgram")!.GetMethod("Run")!.CreateDelegate<Action<CancellationToken>>();
            Assert.Throws<OperationCanceledException>(() => run(default));
        }
        finally
        {
            context.Unload();
        }
    }

    [Theory]
    [InlineData("Goto missing")]
    [InlineData("Gosub missing")]
    [InlineData("Function F()\nGoto missing\nEnd Function")]
    [InlineData("Goto inner\nFunction F()\n.inner\nEnd Function")]
    [InlineData(".mainOnly\nFunction F()\nGoto mainOnly\nEnd Function")]
    [InlineData("Function F()\nGosub lbl\nEnd Function\n.lbl\nReturn")]
    [InlineData("Return 1")]
    [InlineData(".dup\nIf 1 Then\n.dup\nEndIf")]
    [InlineData("Function F()\n.dup\n.dup\nEnd Function")]
    [InlineData(".bad%")]
    [InlineData("Goto bad%")]
    [InlineData("Gosub bad$")]
    public void InvalidGotoGosubOrLabelsProduceBasicDiagnostic(string source) =>
        Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(source, "invalid-goto.bb"));

    private static System.Reflection.Assembly CompileAndLoad(string source, out AssemblyLoadContext context)
    {
        var code = BasicCompiler.Compile(source, "goto-gosub.bb");
        var tree = CSharpSyntaxTree.ParseText(code);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create(Guid.NewGuid().ToString("N"), [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + code);
        stream.Position = 0;
        context = new AssemblyLoadContext(Guid.NewGuid().ToString("N"), true);
        return context.LoadFromStream(stream);
    }
}
