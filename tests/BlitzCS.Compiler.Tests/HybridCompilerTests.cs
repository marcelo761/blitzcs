using BlitzCS.Compiler;
using Xunit;

namespace BlitzCS.Compiler.Tests;

public class HybridCompilerTests
{
    [Fact]
    public void OnlyWindowClosureEndsTheProgramNormally()
    {
        ArrayCompilerTests.WithAssembly("""
            <?cs
            var exit = new System.OperationCanceledException();
            exit.Data["Blitz3DCS.WindowClosed"] = true;
            throw exit;
            ?>
            """, _ => { });
        ArrayCompilerTests.WithAssembly("<?cs throw new System.OperationCanceledException(); ?>",
            _ => { }, assertError: error => Assert.IsType<OperationCanceledException>(error));
    }

    [Fact]
    public void GlobalsAndFunctionsExposeCanonicalBridgeNames()
    {
        var code = BasicCompiler.Compile("Global Answer%=0\nPrint ADD(20,22)\nFunction Add%(Left%,Right%)\nReturn Left+Right\nEnd Function", "hybrid.bb");
        Assert.Contains("public static partial class BB", code);
        Assert.Contains("public static int @answer", code);
        Assert.Contains("public static int @add(int v0, int v1)", code);
        Assert.Contains("global::BB.@add(20, 22)", code);
    }

    [Fact]
    public void InlineAndModuleCSharpKeepCodeAndOriginalLineMappings()
    {
        var code = BasicCompiler.Compile("Global answer%=0\n<?cs module public static class MathBridge { public static int Compute() => BB.add(20,22); } ?>\n<?cs BB.answer = MathBridge.Compute(); ?>\nPrint answer\nFunction Add%(a%,b%)\nReturn a+b\nEnd Function", "hybrid.bb");
        Assert.Contains("public static class MathBridge", code);
        Assert.Contains("BB.answer = MathBridge.Compute();", code);
        Assert.Contains("#line 3 \"hybrid.bb\"", code);
        Assert.Contains("System.Console.WriteLine(global::BB.@answer);", code);
    }

    [Theory]
    [InlineData("<?cs")]
    [InlineData("<?cs module")]
    public void Both_openers_accept_statements_and_declarations_in_one_block(string opener)
    {
        ArrayCompilerTests.WithAssembly($$"""
            Global value% = 1
            {{opener}}
            using System.Collections.Generic;
            BB.value = Bridge.Step(BB.value);
            public static class Bridge
            {
                public static int Step(int current) => new List<int> { current + 2 }[0];
            }
            BB.value = Bridge.Step(BB.value);
            ?>
            value = 10 * value + CS::Bridge.Step(0)
            """, assembly =>
        {
            Assert.Equal(52, assembly.GetType("BB")!.GetField("value")!.GetValue(null));
        }, "mixed.bb");
    }

    [Fact]
    public void Embedded_statements_follow_BASIC_control_flow_and_share_imports()
    {
        ArrayCompilerTests.WithAssembly("""
            Global value%
            If 0 Then
                <?cs module BB.value = -1; ?>
            EndIf
            For i = 1 To 3
                <?cs module BB.value += Math.Abs(-2); ?>
            Next
            <?cs public static class First { } ?>
            <?cs using Twice = System.Int32; ?>
            <?cs namespace Game; public static class Second { public static int Run() => Twice.Parse("7"); } ?>
            value = value + CS::Game.Second.Run()
            """, assembly =>
        {
            Assert.Equal(13, assembly.GetType("BB")!.GetField("value")!.GetValue(null));
        }, "mixed-control.bb");
    }

    [Theory]
    [InlineData("\"?>\"")]
    [InlineData("@\"?>\"")]
    [InlineData("$\"text ?> {42}\"")]
    [InlineData("$\"{\"?>\"}\"")]
    [InlineData("\"\"\"?>\"\"\"")]
    [InlineData("$$\"\"\"?> {{42}}\"\"\"")]
    public void ClosingDelimiterInsideCSharpStringsIsPreserved(string expression)
    {
        var body = $"System.Console.WriteLine({expression});";
        Assert.Contains(body, BasicCompiler.Compile($"<?cs {body} ?>\nPrint 42", "strings.bb"));
    }

    [Fact]
    public void ClosingDelimiterInsideCommentsIsPreserved()
    {
        const string body = "// ?>\n/* ?> */ System.Console.WriteLine(42);";
        Assert.Contains(body, BasicCompiler.Compile($"<?cs {body} ?>", "comments.bb"));
    }

    [Fact]
    public void BasicCanCallCaseSensitiveCSharpStaticMethod()
    {
        var code = BasicCompiler.Compile("<?cs module public static class GameLogic { public static int Add(int a,int b)=>a+b; } ?>\nPrint CS::GameLogic.Add(20,22)", "calls.bb");
        Assert.Contains("global::GameLogic.Add(20, 22)", code);
        Assert.Contains("__BlitzInteger", code);
    }

    [Fact]
    public void Embedded_csharp_reads_and_writes_the_same_implicit_and_declared_BASIC_locals()
    {
        ArrayCompilerTests.WithAssembly("""
            Global total#, text$
            vida# = 40
            Local extra# = 5
            <?cs
            BB.VIDA -= 10;
            Bump(ref BB.extra);
            void Bump(ref float value) => value += 2;
            BB.text = $"BB.vida: {BB.vida:0} ({nameof(BB.vida)})";
            ?>
            total = vida + extra
            """, assembly =>
        {
            var bridge = assembly.GetType("BB")!;
            Assert.Equal(37f, bridge.GetField("total")!.GetValue(null));
            Assert.Equal("BB.vida: 30 (vida)", bridge.GetField("text")!.GetValue(null));
            Assert.Null(bridge.GetField("vida"));
        }, "bridge-local.bb");
    }

    [Fact]
    public void Embedded_csharp_follows_the_BASIC_scope_and_can_still_access_a_shadowed_global()
    {
        ArrayCompilerTests.WithAssembly("""
            Global shared% = 10, result%, observed%
            Local mainOnly% = 5
            <?cs BB.mainOnly++; ?>
            result = Compute(1) + mainOnly
            Function Compute%(shared%)
                Local count% = 20
                <?cs
                BB.shared++;
                BB.count += global::BB.shared;
                BB.observed = ShowGlobal.Read();
                ?>
                Return shared + count
            End Function
            <?cs public static class ShowGlobal { public static int Read() => BB.shared; } ?>
            """, assembly =>
        {
            var bridge = assembly.GetType("BB")!;
            Assert.Equal(38, bridge.GetField("result")!.GetValue(null));
            Assert.Equal(10, bridge.GetField("shared")!.GetValue(null));
            Assert.Equal(10, bridge.GetField("observed")!.GetValue(null));
        }, "bridge-shadowing.bb");
    }

    [Fact]
    public void Embedded_csharp_distinguishes_BASIC_function_calls_from_local_references()
    {
        ArrayCompilerTests.WithAssembly("""
            Global result%
            Local count% = 2
            <?cs
            BB.result = BB.count() + BB
                /* comment */ .count;
            ?>
            Function Count%()
                Return 40
            End Function
            """, assembly =>
        {
            Assert.Equal(42, assembly.GetType("BB")!.GetField("result")!.GetValue(null));
        }, "bridge-call-or-local.bb");
    }

    [Fact]
    public void LocalInitializerReadsGlobalBeforeShadowDeclaration()
    {
        var code = BasicCompiler.Compile("Global answer=42\nFunction ReadValue()\nLocal answer=answer\nReturn answer\nEnd Function", "scope.bb");
        Assert.Contains("v0 = global::BB.@answer;", code);
        Assert.Contains("return v0;", code);
    }

    [Fact]
    public void CSharpAfterEndStillReachesRoslynForValidation()
    {
        var code = BasicCompiler.Compile("End\n<?cs MissingMethod(); ?>", "end.bb");
        Assert.Contains("MissingMethod();", code);
        Assert.True(code.IndexOf("return;", StringComparison.Ordinal) < code.IndexOf("MissingMethod();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Function F()\nGlobal x=0\nEnd Function")]
    [InlineData("Function F()\nFunction G()\nEnd Function\nEnd Function")]
    [InlineData("Return 1")]
    [InlineData("Function F(a,a)\nEnd Function")]
    [InlineData("Function F()\nEnd Function\nPrint F(1)")]
    [InlineData("Print unknown()")]
    [InlineData("x=1\nGlobal x=2")]
    [InlineData("Global x=x")]
    [InlineData("Local x=x")]
    [InlineData("<?cs System.Console.WriteLine(42);")]
    [InlineData("End\nLocal x%\nx#=1")]
    public void InvalidScopesAndUnsupportedTypesAreRejected(string source) =>
        Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(source, "bad.bb"));
}
