using System.Reflection;
using BlitzCS.Compiler;
using Xunit;

namespace BlitzCS.Compiler.Tests;

/// <summary>Bidirectional BASIC/C# type matrix, optional static CS:: parameters, diagnostics and zero-alloc checks.</summary>
public sealed class InteropMatrixTests
{
    private static object? Global(Assembly assembly, string name) =>
        assembly.GetType("BB")!.GetField(name.ToLowerInvariant())!.GetValue(null);

    [Fact]
    public void Cs_static_calls_support_trailing_optional_parameters_and_overload_tie_breaking()
    {
        ArrayCompilerTests.WithAssembly("""
            Global r1%, r2%, r3%, r4%, r5%, r6$, r7%, r8%
            <?cs module
            public static class OptionalApi
            {
                public static int Add(int a, int b = 10, int c = 100) => a + b + c;
                public static string Tag(string name, string prefix = "[", string suffix = "]") => prefix + name + suffix;
                public static int Pick(int a) => 1;
                public static int Pick(int a, int b = 5) => 2;
                public static int PreferExact(int a, int b = 1) => 10 + a + b;
                public static int PreferExact(float a) => 20;
                public static int NonPrimitiveOptional(int a, double extra = 2.5) => a + (int)(extra * 2);
                public static float FloatOpt(int a, float scale = 2.5f) => a * scale;
            }
            ?>
            r1 = CS::OptionalApi.Add(1)
            r2 = CS::OptionalApi.Add(1, 2)
            r3 = CS::OptionalApi.Add(1, 2, 3)
            r4 = CS::OptionalApi.Pick(9)
            r5 = CS::OptionalApi.PreferExact(3)
            r6 = CS::OptionalApi.Tag("ok")
            r7 = CS::OptionalApi.NonPrimitiveOptional(7)
            r8 = Int(CS::OptionalApi.FloatOpt(4))
            """, assembly =>
        {
            Assert.Equal(111, Global(assembly, "r1"));
            Assert.Equal(103, Global(assembly, "r2"));
            Assert.Equal(6, Global(assembly, "r3"));
            Assert.Equal(1, Global(assembly, "r4"));
            Assert.Equal(14, Global(assembly, "r5"));
            Assert.Equal("[ok]", Global(assembly, "r6"));
            Assert.Equal(12, Global(assembly, "r7"));
            Assert.Equal(10, Global(assembly, "r8"));
        }, "optional-static.bb");
    }

    [Fact]
    public void Cs_static_optional_calls_reject_missing_required_and_excess_arguments()
    {
        const string header = """
            <?cs module
            public static class OptionalApi
            {
                public static int Add(int a, int b = 10) => a + b;
            }
            ?>

            """;
        var missing = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(header + "x = CS::OptionalApi.Add()", "opt-err.bb"));
        Assert.Equal("BCS1008", missing.Code);
        Assert.Contains("BCS1008", missing.Message);

        var excess = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(header + "x = CS::OptionalApi.Add(1, 2, 3)", "opt-err.bb"));
        Assert.Equal("BCS1008", excess.Code);
    }

    [Fact]
    public void Dim_arrays_support_1d_to_4d_redim_type_and_csharp_reference_elements()
    {
        ArrayCompilerTests.WithAssembly("""
            <?cs module
            namespace Matrix
            {
                public sealed class Box { public int Value { get; set; } }
            }
            ?>
            Type Entry
              Field name$
              Field box.CS::Matrix.Box
            End Type
            Dim a1%(3)
            Dim a2%(2, 3)
            Dim a3%(2, 2, 2)
            Dim a4%(1, 1, 1, 1)
            Dim objs.Entry(1)
            Dim refs.CS::Matrix.Box(2)
            Global out1%, out2%, out3%, out4%, outLen%, outRank%, outRedim%, outEntry$, outEntryBox%, outRef%
            a1(3) = 11
            a2(2, 3) = 22
            a3(1, 2, 0) = 33
            a4(1, 0, 1, 1) = 44
            <?cs
            BB.Arrays.@a1[3] += 1;
            BB.Arrays.@a2[2, 3] += 2;
            BB.Arrays.@a3[1, 2, 0] += 3;
            BB.Arrays.@a4[1, 0, 1, 1] += 4;
            BB.@out1 = BB.Arrays.@a1[3];
            BB.@out2 = BB.Arrays.@a2[2, 3];
            BB.@out3 = BB.Arrays.@a3[1, 2, 0];
            BB.@out4 = BB.Arrays.@a4[1, 0, 1, 1];
            BB.@outrank = BB.Arrays.@a4.Rank;
            BB.@outlen = BB.Arrays.@a3.Length(1);
            BB.Arrays.@refs[1] = new Matrix.Box { Value = 55 };
            var entry = BB.Types.entry.New();
            entry.@name = "alpha";
            entry.@box = new Matrix.Box { Value = 77 };
            BB.Arrays.@objs[0] = entry;
            ?>
            outRef = CS::(refs(1)).Value
            outEntry = objs(0)\name
            outEntryBox = CS::(objs(0)\box).Value
            Dim a3%(3, 3, 3)
            <?cs
            BB.@outredim = BB.Arrays.@a3.Length(0) * 100 + BB.Arrays.@a3[1, 2, 0];
            ?>
            """, assembly =>
        {
            Assert.Equal(12, Global(assembly, "out1"));
            Assert.Equal(24, Global(assembly, "out2"));
            Assert.Equal(36, Global(assembly, "out3"));
            Assert.Equal(48, Global(assembly, "out4"));
            Assert.Equal(4, Global(assembly, "outRank"));
            Assert.Equal(3, Global(assembly, "outLen"));
            Assert.Equal(55, Global(assembly, "outRef"));
            Assert.Equal("alpha", Global(assembly, "outEntry"));
            Assert.Equal(77, Global(assembly, "outEntryBox"));
            Assert.Equal(400, Global(assembly, "outRedim"));
        }, "matrix-dim.bb");
    }

    [Fact]
    public void Dim_array_length_rejects_out_of_range_axis_with_blitz_style_message()
    {
        ArrayCompilerTests.WithAssembly("""
            Dim grid%(2, 3)
            <?cs _ = BB.Arrays.@grid.Length(2); ?>
            """, _ => { }, "matrix-axis.bb", error =>
            Assert.Equal("C#: Array 'grid': axis 2 is outside 0..1.", error.Message));
    }

    [Fact]
    public void Dim_array_3d_csharp_access_reports_bounds_error()
    {
        ArrayCompilerTests.WithAssembly("""
            Dim cube%(1, 1, 1)
            <?cs BB.Arrays.@cube[0, 2, 0] = 1; ?>
            """, _ => { }, "matrix-3d-bounds.bb", error =>
            Assert.Equal("C#: Array 'cube': index 2 on axis 2 is outside 0..1.", error.Message));
    }

    [Fact]
    public void Delegates_and_callbacks_round_trip_between_basic_and_csharp()
    {
        ArrayCompilerTests.WithAssembly("""
            Global r1%, r2%, r3$, r4%
            <?cs module
            public static class DelegateApi
            {
                public delegate int IntTransform(int value);
                public static int Apply(IntTransform fn, int value) => fn(value);
                public static System.Func<int, int> GetBasicDouble() => BB.doubleit;
                public static int RunAction(System.Action action) { action(); return 1; }
                public static string RunFunc(System.Func<string, string> fn, string input) => fn(input);
            }
            ?>
            Local fn.CS::System.Func<int, int> = CS::DelegateApi.GetBasicDouble()
            r1 = CS::(fn).Invoke(21)
            <?cs
            BB.@r2 = DelegateApi.Apply(BB.doubleit, 15);
            BB.@r3 = DelegateApi.RunFunc(BB.wrap, "cb");
            BB.@r4 = DelegateApi.RunAction(() => _ = BB.bump());
            ?>
            Function DoubleIt%(v%)
                Return v * 2
            End Function
            Function Wrap$(s$)
                Return "<" + s + ">"
            End Function
            Function Bump%()
                Return 0
            End Function
            """, assembly =>
        {
            Assert.Equal(42, Global(assembly, "r1"));
            Assert.Equal(30, Global(assembly, "r2"));
            Assert.Equal("<cb>", Global(assembly, "r3"));
            Assert.Equal(1, Global(assembly, "r4"));
        }, "matrix-delegates.bb");
    }

    [Fact]
    public void Csharp_can_catch_exception_thrown_by_basic_function()
    {
        ArrayCompilerTests.WithAssembly("""
            Dim values%(1)
            Global caught%
            Global detail$
            <?cs
            try
            {
                _ = BB.boom();
            }
            catch (System.InvalidOperationException ex)
            {
                BB.@caught = 1;
                BB.@detail = ex.Message;
            }
            ?>
            Function Boom%()
                Return values(5)
            End Function
            """, assembly =>
        {
            Assert.Equal(1, Global(assembly, "caught"));
            Assert.Contains("Array 'values'", (string)Global(assembly, "detail")!);
        }, "matrix-catch-basic.bb");
    }

    [Fact]
    public void Primitive_type_matrix_covers_widening_and_null_string_normalization_in_both_directions()
    {
        ArrayCompilerTests.WithAssembly("""
            Global i%, b%, sb%, s%, us%, c%, f#, text$, nullStr$
            <?cs module
            public static class Primitives
            {
                public static byte ByteVal = 200;
                public static sbyte SByteVal = -42;
                public static short ShortVal = -1234;
                public static ushort UShortVal = 50000;
                public static char CharVal = 'Z';
                public static string Echo(string s) => s is null ? "WAS_NULL" : "[" + s + "]";
                public static string GetNull() => null;
                public static float Sum(float a, float b) => a + b;
                public static int BasicRoundTrip() => BB.takeint(BB.takefloat(2.5f));
            }
            ?>
            i = CS::Primitives.BasicRoundTrip()
            b = CS::Primitives.ByteVal
            sb = CS::Primitives.SByteVal
            s = CS::Primitives.ShortVal
            us = CS::Primitives.UShortVal
            c = CS::Primitives.CharVal
            f = CS::Primitives.Sum(1, 2.5)
            text = CS::Primitives.Echo("hi")
            nullStr = CS::Primitives.GetNull()
            Function TakeFloat#(x#)
                Return x + 1.0
            End Function
            Function TakeInt%(x#)
                Return Int(x * 2)
            End Function
            """, assembly =>
        {
            Assert.Equal(7, Global(assembly, "i"));
            Assert.Equal(200, Global(assembly, "b"));
            Assert.Equal(-42, Global(assembly, "sb"));
            Assert.Equal(-1234, Global(assembly, "s"));
            Assert.Equal(50000, Global(assembly, "us"));
            Assert.Equal((int)'Z', Global(assembly, "c"));
            Assert.Equal(3.5f, Global(assembly, "f"));
            Assert.Equal("[hi]", Global(assembly, "text"));
            Assert.Equal("", Global(assembly, "nullStr"));
        }, "matrix-primitives.bb");
    }

    [Fact]
    public void Blitz_arrays_cannot_cross_cs_bridge_but_elements_can()
    {
        const string mod = """
            <?cs module
            public static class VecApi
            {
                public static int Take(int x) => x;
            }
            ?>

            """;
        var localVec = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "Local v%[3]\nx = CS::VecApi.Take(v)", "vec.bb"));
        Assert.Equal("BCS1003", localVec.Code);
        Assert.Equal("vec.bb", localVec.SourcePath);

        var globalVec = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "Global v%[3]\nx = CS::VecApi.Take(v)", "vec.bb"));
        Assert.Equal("BCS1003", globalVec.Code);

        var fieldVec = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "Type T\nField v%[3]\nEnd Type\np.T = New T\nx = CS::VecApi.Take(p\\v)", "vec.bb"));
        Assert.Equal("BCS1003", fieldVec.Code);

        // Passing individual elements works.
        ArrayCompilerTests.WithAssembly(mod + """
            Global v%[3], outVal%
            v[2] = 42
            outVal = CS::VecApi.Take(v[2])
            """, assembly => Assert.Equal(42, Global(assembly, "outVal")), "vec-elem.bb");
    }

    [Fact]
    public void All_interop_diagnostics_report_stable_codes_and_source_positions()
    {
        const string module = """
            <?cs module
            namespace D
            {
                public abstract class Base { }
                public class Child : Base
                {
                    public const int Limit = 1;
                    public static readonly int Fixed = 2;
                    public static int GetOnly { get; } = 3;
                    private static int _s;
                    public static int WriteOnly { set { _s = value; } }
                    public static int Count = 4;
                    public static double BadDouble = 1.0;
                    public static int Ping() => 5;
                    public static void VoidOp() { }
                    public static int Amb(int a, float b) => 1;
                    public static int Amb(float a, int b) => 2;
                    public static int Opt(int a, int b = 2) => a + b;
                    public int Inst = 9;
                    public int InstProp { get; private set; }
                    public int InstCall(int x) => x;
                    public string BadInstReturn() => "";
                    public double UnsupportedInstReturn() => 1.0;
                    public static double UnsupportedStaticReturn() => 1.0;
                }
            }
            ?>

            """;

        void ExpectCode(string code, string source, int expectedLineOffset)
        {
            var ex = Assert.Throws<BasicDiagnosticException>(() =>
                BasicCompiler.Compile(module + source, "diag.bb"));
            Assert.Equal(code, ex.Code);
            Assert.Contains($"diag.bb({27 + expectedLineOffset},", ex.Message);
            Assert.Contains(code, ex.Message);
        }

        ExpectCode("BCS1001", "Local x.CS::D.NoSuchType", 1);
        ExpectCode("BCS1002", "Local n% = 1\nLocal x.CS::D.Child = CS::Cast(D.Child, n)", 2);
        ExpectCode("BCS1004", "Print CS::(1).Inst", 1);
        ExpectCode("BCS1005", "Local x.CS::D.Base = CS::New D.Base()", 1);
        ExpectCode("BCS1006", "Local x.CS::D.Child\nPrint CS::(x).NoSuch()", 2);
        ExpectCode("BCS1007", "Print CS::D.Child.Amb(1, 1)", 1);
        ExpectCode("BCS1008", "Print CS::D.Child.Missing()", 1);
        ExpectCode("BCS1008", "Print CS::D.Child.Opt()", 1);
        ExpectCode("BCS1009", "Print CS::D.Child.UnsupportedStaticReturn()", 1);
        ExpectCode("BCS1009", "Local x.CS::D.Child\nPrint CS::(x).UnsupportedInstReturn()", 2);
        ExpectCode("BCS1010", "Print CS::D.Child.NoField", 1);
        ExpectCode("BCS1011", "Print CS::D.Child.Ping", 1);
        ExpectCode("BCS1012", "Print CS::D.Child.Inst", 1);
        ExpectCode("BCS1012", "Local x.CS::D.Child\nPrint CS::(x).Count", 2);
        ExpectCode("BCS1013", "Print CS::D.Child.WriteOnly", 1);
        ExpectCode("BCS1013", "CS::D.Child.GetOnly = 1", 1);
        ExpectCode("BCS1013", "Local x.CS::D.Child\nCS::(x).InstProp = 1", 2);
        ExpectCode("BCS1014", "CS::D.Child.Limit = 2", 1);
        ExpectCode("BCS1014", "CS::D.Child.Fixed = 2", 1);
        ExpectCode("BCS1015", "x# = CS::D.Child.BadDouble", 1);
        ExpectCode("BCS1016", "CS::D.Child.NoField = 1", 1);
        ExpectCode("BCS1017", "CS::D.Child.Count = \"bad\"", 1);
        ExpectCode("BCS1031", "Const X = CS::D.Child.Limit", 1);
        ExpectCode("BCS1031", "Const X = CS::D.Child.Ping()", 1);
        ExpectCode("BCS1032", "x = CS::D.Child.VoidOp()", 1);
        ExpectCode("BCS1033", "x = UnknownExternal(1)", 1);
        ExpectCode("BCS1030", "Global clash% = 1\nFunction Clash%()\nReturn 2\nEnd Function", 1);

        var globalColon = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile("Global x%\n<?cs\nfor (global::BB.x = 0; global::BB.x < 1; global:BB.x++) {}\n?>", "diag.bb"));
        Assert.Equal("BCS1020", globalColon.Code);

        var wrongFn = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile("Function A%()\nLocal v%\n<?cs BB::B.v++; ?>\nEnd Function\nFunction B%()\nLocal v%\nEnd Function", "diag.bb"));
        Assert.Equal("BCS1021", wrongFn.Code);

        var missingLocal = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile("Function A%()\n<?cs BB::A.nope++; ?>\nEnd Function", "diag.bb"));
        Assert.Equal("BCS1022", missingLocal.Code);
    }

    [Fact]
    public void External_diagnostics_report_stable_codes_and_positions()
    {
        var registry = ExternalFunctionRegistry.FromSignatures([
            new ExternalFunctionSignature("Pair", ExternalValueType.Integer, [ExternalValueType.Integer, ExternalValueType.Integer]),
            new ExternalFunctionSignature("DataPtr", ExternalValueType.Void, [ExternalValueType.Integer]) { DataPointerParameters = [0] },
            new ExternalFunctionSignature("StructPtr", ExternalValueType.Void, [ExternalValueType.PointerIn]),
        ]);

        void Expect(string code, string source, int line)
        {
            var ex = Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(source, "ext.bb", registry));
            Assert.Equal(code, ex.Code);
            Assert.Contains($"ext.bb({line},", ex.Message);
            Assert.Contains(code, ex.Message);
        }

        Expect("BCS1034", "x = Pair(1, 2, 3)", 1);
        Expect("BCS1035", "DataPtr(\"bad\")", 1);
        Expect("BCS1036", "x = Pair(1)", 1);
        Expect("BCS1037", "StructPtr(1)", 1);
        Expect("BCS1037", "Type Empty\nEnd Type\ne.Empty = New Empty\nStructPtr(e)", 4);
        Expect("BCS1037", "Type Bad\nField s$\nEnd Type\nb.Bad = New Bad\nStructPtr(b)", 5);
    }

    [Fact]
    public void Hot_loop_cs_primitive_and_3d_array_calls_do_not_allocate()
    {
        ArrayCompilerTests.WithAssembly("""
            Dim cube%(3, 3, 3)
            Global sink%, fsink#
            <?cs module
            public static class HotApi
            {
                public static int Add(int a, int b) => a + b;
                public static float Mul(float a, float b) => a * b;
                public static int Opt(int a, int b = 3) => a + b;
                public static long Measure(int iterations)
                {
                    int acc = 0;
                    float facc = 1.0f;
                    // Warm up JIT.
                    for (int i = 0; i < 10_000; i++)
                    {
                        acc = Add(acc, i & 7);
                        facc = Mul(facc, 1.0001f);
                        acc = Opt(acc);
                        BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3] = acc;
                        acc ^= BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3];
                    }
                    long before = System.GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < iterations; i++)
                    {
                        acc = Add(acc, i & 7);
                        facc = Mul(facc, 1.0001f);
                        acc = Opt(acc);
                        BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3] = acc;
                        acc ^= BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3];
                    }
                    long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
                    BB.@sink = acc;
                    BB.@fsink = facc;
                    return allocated;
                }
            }
            ?>
            cube(0, 0, 0) = 1
            """, assembly =>
        {
            var measure = assembly.GetType("HotApi")!.GetMethod("Measure")!;
            // One-time runtime work (tiered JIT promotion under a loaded test host) can land inside
            // the measured window. A real per-call allocation repeats on every pass, so keep the
            // smallest of a few passes.
            var allocated = long.MaxValue;
            for (var pass = 0; pass < 3 && allocated != 0; pass++)
                allocated = Math.Min(allocated, (long)measure.Invoke(null, [100_000])!);
            Assert.Equal(0L, allocated);
        }, "hot-alloc.bb");
    }

    [Fact]
    public void Cs_static_member_reads_chain_through_fields_properties_and_methods()
    {
        ArrayCompilerTests.WithAssembly("""
            Global r1%, r2%, r3$, r4%, r5%, r6$, r7%
            <?cs module
            namespace ChainNs
            {
                public sealed class Leaf
                {
                    public int Value { get; set; }
                    public string Tag = "leaf";
                    public readonly int Fixed = 9;
                    public int Add(int a, int b = 5) => Value + a + b;
                    public void SetValue(int v) => Value = v;
                    public Leaf Self() => this;
                }
                public sealed class Holder
                {
                    public Leaf Current = new() { Value = 10 };
                    public Leaf Prop { get; set; } = new() { Value = 20 };
                }
                public static class Root
                {
                    public static Holder Instance = new();
                    public static Holder Current { get; } = new();
                    public static string TextProp { get; } = "hello";
                    public static int Ping() => 1;
                }
            }
            ?>
            r1 = CS::ChainNs.Root.Instance.Current.Value
            r2 = CS::ChainNs.Root.Current.Prop.Add(3)
            r3 = CS::ChainNs.Root.Instance.Prop.Tag
            CS::ChainNs.Root.Instance.Current.Value = 40
            r4 = CS::ChainNs.Root.Instance.Current.Value
            CS::ChainNs.Root.Current.Prop.SetValue(50)
            r5 = CS::ChainNs.Root.Current.Prop.Self().Value
            r6 = CS::ChainNs.Root.Current.Prop.Self().Tag
            r7 = CS::ChainNs.Root.Instance.Current.Fixed
            """, assembly =>
        {
            Assert.Equal(10, Global(assembly, "r1"));
            Assert.Equal(28, Global(assembly, "r2"));
            Assert.Equal("leaf", Global(assembly, "r3"));
            Assert.Equal(40, Global(assembly, "r4"));
            Assert.Equal(50, Global(assembly, "r5"));
            Assert.Equal("leaf", Global(assembly, "r6"));
            Assert.Equal(9, Global(assembly, "r7"));
        }, "chain-static.bb");

        const string mod = """
            <?cs module
            namespace ChainNs
            {
                public sealed class Leaf { public readonly int Fixed = 9; public int Value; }
                public sealed class Holder { public Leaf Current = new(); }
                public static class Root
                {
                    public static Holder Instance = new();
                    public static string Text = "hi";
                    public static int Ping() => 1;
                }
                public sealed class WithInst { public Holder Inst = new(); }
            }
            ?>

            """;

        var missing = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "x = CS::ChainNs.Root.Instance.Current.NoSuch", "chain-err.bb"));
        Assert.Equal("BCS1010", missing.Code);

        var methodNoParens = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "x = CS::ChainNs.Root.Ping.ToString", "chain-err.bb"));
        Assert.Equal("BCS1011", methodNoParens.Code);

        var readOnlyWrite = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "CS::ChainNs.Root.Instance.Current.Fixed = 1", "chain-err.bb"));
        Assert.Equal("BCS1014", readOnlyWrite.Code);

        var nonManagedReceiver = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "x = CS::ChainNs.Root.Text.Length", "chain-err.bb"));
        Assert.Equal("BCS1004", nonManagedReceiver.Code);

        var instRoot = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(mod + "x = CS::ChainNs.WithInst.Inst.Current.Value", "chain-err.bb"));
        Assert.Equal("BCS1012", instRoot.Code);
    }

    [Fact]
    public void Bridge_probe_exposes_real_bb_types_and_bb_arrays_shapes_to_csharp_modules()
    {
        ArrayCompilerTests.WithAssembly("""
            Type Unit
              Field name$
              Field hp%
              Field tags%[2]
            End Type
            If 1 Then
              Dim scores%(2, 1)
            EndIf
            Dim roster.Unit(2)
            Global outHp%, outName$, outGrid%, outSum%, outRank%, outLen%, outHandleMatch%, outTag%, outEachCount%
            <?cs module
            public static class ProbeConsumer
            {
                public static BB.Types.unit SpawnAndStore(int slot, string name, int hp, int tag0)
                {
                    var u = BB.Types.unit.New();
                    u.@name = name;
                    u.@hp = hp;
                    u.@tags.Element(0, "C#") = tag0;
                    BB.Arrays.@roster[slot] = u;
                    return u;
                }
                public static int ReadAndDelete(BB.Types.unit u)
                {
                    int h = BB.Types.unit.Handle(u);
                    var resolved = BB.Types.unit.Object(h);
                    int count = 0;
                    foreach (var item in BB.Types.unit.Each())
                    {
                        _ = BB.Arrays.@scores[count, 0];
                        count++;
                    }
                    int matches = object.ReferenceEquals(u, resolved) ? 1 : 0;
                    int tag0 = u.@tags.Element(0, "C#");
                    BB.Arrays.@scores[0, 1] = u.@hp + tag0;
                    _ = BB.Types.unit.First();
                    _ = BB.Types.unit.Last();
                    return matches * 1000 + count * 100 + tag0;
                }
                public static __BlitzArray<int> GetScores() => BB.Arrays.@scores;
                public static int SumArray(__BlitzArray<int> arr)
                {
                    int sum = 0;
                    for (int i = 0; i < arr.Length(0); i++)
                        for (int j = 0; j < arr.Length(1); j++)
                            sum += arr[i, j];
                    return sum;
                }
                public static void ClearAll() => BB.Types.unit.DeleteEach();
            }
            ?>
            scores(0, 0) = 10
            scores(1, 0) = 20
            Local a.Unit = CS::ProbeConsumer.SpawnAndStore(0, "Alpha", 40, 7)
            Local b.Unit = CS::ProbeConsumer.SpawnAndStore(1, "Beta", 50, 8)
            Local packed% = CS::ProbeConsumer.ReadAndDelete(a)
            outHandleMatch = packed / 1000
            outEachCount = (packed Mod 1000) / 100
            outTag = packed Mod 100
            outHp = roster(0)\hp
            outName = roster(0)\name
            outGrid = scores(0, 1)
            Local s.CS::__BlitzArray<int> = CS::ProbeConsumer.GetScores()
            outSum = CS::ProbeConsumer.SumArray(s)
            outRank = CS::(s).Rank
            outLen = CS::BB.Arrays.scores.Length(0)
            CS::ProbeConsumer.ClearAll()
            """, assembly =>
        {
            Assert.Equal(1, Global(assembly, "outHandleMatch"));
            Assert.Equal(2, Global(assembly, "outEachCount"));
            Assert.Equal(7, Global(assembly, "outTag"));
            Assert.Equal(40, Global(assembly, "outHp"));
            Assert.Equal("Alpha", Global(assembly, "outName"));
            Assert.Equal(47, Global(assembly, "outGrid"));
            Assert.Equal(77, Global(assembly, "outSum"));
            Assert.Equal(2, Global(assembly, "outRank"));
            Assert.Equal(3, Global(assembly, "outLen"));
        }, "probe-shapes.bb");
    }

    [Fact]
    public void Csharp_type_syntax_supports_closed_generics_and_rejects_unsupported_types_with_bcs1001()
    {
        ArrayCompilerTests.WithAssembly("""
            Global tupItem1%, tupItem2$, nestedCount%, arrLen%
            <?cs module
            public static class GenApi
            {
                public static System.Tuple<int, string> MakeTuple(int a, string b) => System.Tuple.Create(a, b);
                public static System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>> MakeNested()
                {
                    var d = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>();
                    d["a"] = new System.Collections.Generic.List<int> { 1, 2, 3 };
                    return d;
                }
                public static int[] MakeInts() => new[] { 10, 20, 30 };
            }
            ?>
            Local t.CS::System.Tuple<int, string> = CS::GenApi.MakeTuple(7, "ok")
            tupItem1 = CS::(t).Item1
            tupItem2 = CS::(t).Item2
            Local nested.CS::System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>> = CS::GenApi.MakeNested()
            nestedCount = CS::(nested).Count
            Local nums.CS::int[] = CS::GenApi.MakeInts()
            arrLen = CS::(nums).Length
            """, assembly =>
        {
            Assert.Equal(7, Global(assembly, "tupItem1"));
            Assert.Equal("ok", Global(assembly, "tupItem2"));
            Assert.Equal(1, Global(assembly, "nestedCount"));
            Assert.Equal(3, Global(assembly, "arrLen"));
        }, "gen-types.bb");

        void ExpectBcs1001(string source, string snippet, int expectedLine)
        {
            var ex = Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(source, "bad-type.bb"));
            Assert.Equal("BCS1001", ex.Code);
            Assert.Equal(expectedLine, ex.Line);
            Assert.Contains(snippet, ex.Message);
        }

        ExpectBcs1001("Local x.CS::int?", "Nullable type", 1);
        ExpectBcs1001("Local x.CS::System.String?", "Nullable type", 1);
        ExpectBcs1001("Local x.CS::System.Collections.Generic.List<int?>", "Nullable type", 1);
        ExpectBcs1001("Local x.CS::(int, string)", "tuple", 1);
        ExpectBcs1001("Local x.CS::System.ValueTuple<int, string>", "ValueTuple", 1);
        ExpectBcs1001("Local x.CS::System.Nullable<int>", "Nullable<T>", 1);
        ExpectBcs1001("Local x.CS::System.Collections.Generic.List<>", "Open generic", 1);
        ExpectBcs1001("Local x.CS::System.Object", "System.Object", 1);
        ExpectBcs1001("Local x.CS::bool", "bool", 1);
        ExpectBcs1001("Local x.CS::double", "double", 1);
        ExpectBcs1001("Local x.CS::long", "long", 1);
        ExpectBcs1001("Local y.CS::System.String\nLocal x.CS::System.String = CS::Cast((int, string), y)", "tuple", 2);
        ExpectBcs1001("Local x.CS::System.String = CS::New (int, string)(1, \"a\")", "tuple", 1);
        ExpectBcs1001("Local y.CS::System.String\nLocal x.CS::System.String = CS::Cast(int?, y)", "Nullable type", 2);
    }

    [Fact]
    public void Equality_compares_basic_type_instances_and_compatible_csharp_references_by_identity()
    {
        ArrayCompilerTests.WithAssembly("""
            Type Player
              Field name$
            End Type
            Global sameCs%, diffCs%, sameObjLR%, sameObjRL%, neqObjLR%, neqObjRL%, diffObj%, afterDelObj%, afterDelNull%, afterDelBasicNull%, refNull%, baseChildLR%, baseChildRL%
            <?cs module
            public interface IUnit { }
            public class BaseUnit : IUnit { }
            public sealed class ChildUnit : BaseUnit { }
            public sealed class Unrelated { }
            public static class RefApi
            {
                public static BB.Types.player Echo(BB.Types.player p) => p;
                public static BB.Types.player Other() => BB.Types.player.New();
                public static __BlitzObject AsBase(BB.Types.player p) => p;
            }
            ?>
            Local p1.Player = New Player
            Local p2.Player = CS::RefApi.Other()
            sameCs = p1 = CS::RefApi.Echo(p1)
            diffCs = p1 <> p2
            Local o.CS::__BlitzObject = CS::RefApi.AsBase(p1)
            Local oNull.CS::__BlitzObject = Null
            sameObjLR = p1 = o
            sameObjRL = o = p1
            neqObjLR = p1 <> o
            neqObjRL = o <> p1
            diffObj = p2 = o
            refNull = oNull = Null
            Delete p1
            afterDelObj = p1 = o
            afterDelNull = o = Null
            afterDelBasicNull = p1 = Null
            Local child.CS::ChildUnit = CS::New ChildUnit()
            Local b.CS::BaseUnit = child
            baseChildLR = child = b
            baseChildRL = b = child
            """, assembly =>
        {
            Assert.Equal(1, Global(assembly, "sameCs"));
            Assert.Equal(1, Global(assembly, "diffCs"));
            Assert.Equal(1, Global(assembly, "sameObjLR"));
            Assert.Equal(1, Global(assembly, "sameObjRL"));
            Assert.Equal(0, Global(assembly, "neqObjLR"));
            Assert.Equal(0, Global(assembly, "neqObjRL"));
            Assert.Equal(0, Global(assembly, "diffObj"));
            Assert.Equal(1, Global(assembly, "refNull"));
            Assert.Equal(1, Global(assembly, "afterDelObj"));
            Assert.Equal(0, Global(assembly, "afterDelNull"));
            Assert.Equal(1, Global(assembly, "afterDelBasicNull"));
            Assert.Equal(1, Global(assembly, "baseChildLR"));
            Assert.Equal(1, Global(assembly, "baseChildRL"));
        }, "type-cs-equality.bb");

        var unrelated = Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile("""
            Type Player
              Field name$
            End Type
            <?cs module
            public sealed class Unrelated { }
            ?>
            Local p.Player = New Player
            Local u.CS::Unrelated = CS::New Unrelated()
            x = p = u
            """, "bad-eq.bb"));
        Assert.Contains("equality only with the same Type or Null", unrelated.Message);
    }
}
