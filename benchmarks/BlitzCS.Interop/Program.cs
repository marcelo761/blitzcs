using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using BlitzCS.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Hot-loop microbenchmark for compiled BASIC/C# interop (CS::, BB., BB.Arrays 3D).
// Verifies median wall time and per-call allocations on the calling thread.
var iterations = args.Length == 0 ? 500_000 : int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
if (iterations is < 1 or > 20_000_000) throw new ArgumentOutOfRangeException(nameof(iterations));

const string basicSource = """
    Dim cube%(3, 3, 3)
    Global sink%, fsink#
    <?cs module
    public static class InteropBench
    {
        public sealed class Counter
        {
            public int Value;
            public int Step(int delta) { Value += delta; return Value; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int AddInt(int a, int b) => a + b;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static float AddFloat(float a, float b) => a + b;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int AddOptional(int a, int b = 3) => a + b;

        public static long RunCsStaticInt(int n)
        {
            int acc = 0;
            for (int i = 0; i < n; i++) acc = AddInt(acc, i & 7);
            BB.@sink = acc;
            return acc;
        }
        public static long RunCsStaticFloat(int n)
        {
            float acc = 0f;
            for (int i = 0; i < n; i++) acc = AddFloat(acc, 0.25f);
            BB.@fsink = acc;
            return (long)acc;
        }
        public static long RunCsStaticOptional(int n)
        {
            int acc = 0;
            for (int i = 0; i < n; i++) acc = AddOptional(acc);
            BB.@sink = acc;
            return acc;
        }
        public static long RunCsInstance(int n)
        {
            var c = new Counter();
            for (int i = 0; i < n; i++) c.Step(1);
            BB.@sink = c.Value;
            return c.Value;
        }
        public static long RunBbCallInt(int n)
        {
            int acc = 0;
            for (int i = 0; i < n; i++) acc = BB.basicadd(acc, i & 7);
            BB.@sink = acc;
            return acc;
        }
        public static long RunArray3D(int n)
        {
            int acc = 0;
            for (int i = 0; i < n; i++)
            {
                BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3] = acc;
                acc = BB.Arrays.@cube[i & 3, (i >> 2) & 3, (i >> 4) & 3] + 1;
            }
            BB.@sink = acc;
            return acc;
        }
    }
    ?>
    Function BasicAdd%(a%, b%)
        Return a + b
    End Function
    """;

var generated = BasicCompiler.Compile(basicSource, "bench.bb");
var tree = CSharpSyntaxTree.ParseText(generated, new CSharpParseOptions(LanguageVersion.CSharp14));
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var compilation = CSharpCompilation.Create("BlitzCsInteropBench", [tree], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

using var ms = new MemoryStream();
var emit = compilation.Emit(ms);
if (!emit.Success)
    throw new InvalidOperationException(string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
ms.Position = 0;

var alc = new AssemblyLoadContext("bench", isCollectible: true);
var asm = alc.LoadFromStream(ms);
var benchType = asm.GetType("InteropBench", throwOnError: true)!;

// Also benchmark emitted BASIC For-loop calling CS:: directly.
// Use NoInlining and write to observable globals so the JIT cannot fold the loop to a closed-form constant.
const string basicHotLoop = """
    Global total%
    Global ftotal#
    <?cs module
    public static class BasicLoopTarget
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int Add(int a, int b) => a + b;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static float AddF(float a, float b) => a + b;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int AddOpt(int a, int b = 3) => a + b;
        public static int MixInlined(int a, int b) => unchecked((a * 3 + b) ^ (b >> 1));
    }
    ?>
    Function BenchInt%(n%)
        Local acc% = 0
        For i = 1 To n
            acc = CS::BasicLoopTarget.Add(acc, i And 7)
        Next
        total = acc
        Return acc
    End Function
    Function BenchFloat%(n%)
        Local acc# = 0.0
        For i = 1 To n
            acc = CS::BasicLoopTarget.AddF(acc, 0.25)
        Next
        ftotal = acc
        Return Int(acc)
    End Function
    Function BenchOpt%(n%)
        Local acc% = 0
        For i = 1 To n
            acc = CS::BasicLoopTarget.AddOpt(acc)
        Next
        total = acc
        Return acc
    End Function
    Function BenchIntInlined%(n%)
        Local acc% = 0
        For i = 1 To n
            acc = CS::BasicLoopTarget.MixInlined(acc, i)
        Next
        total = acc
        Return acc
    End Function
    """;

var loopGen = BasicCompiler.Compile(basicHotLoop, "loop-bench.bb");
var loopTree = CSharpSyntaxTree.ParseText(loopGen, new CSharpParseOptions(LanguageVersion.CSharp14));
var loopComp = CSharpCompilation.Create("BlitzCsInteropLoopBench", [loopTree], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
using var loopMs = new MemoryStream();
var loopEmit = loopComp.Emit(loopMs);
if (!loopEmit.Success)
    throw new InvalidOperationException(string.Join(Environment.NewLine, loopEmit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
loopMs.Position = 0;
var loopAsm = alc.LoadFromStream(loopMs);
var bbLoop = loopAsm.GetType("BB", throwOnError: true)!;

var results = new List<object>();

var directBaseline = (Func<int, long>)DirectBaseline.RunInt;
var runCsStaticInt = Bind(benchType, "RunCsStaticInt");
var runCsStaticFloat = Bind(benchType, "RunCsStaticFloat");
var runCsStaticOptional = Bind(benchType, "RunCsStaticOptional");
var runCsInstance = Bind(benchType, "RunCsInstance");
var runBbCallInt = Bind(benchType, "RunBbCallInt");
var runArray3D = Bind(benchType, "RunArray3D");
var basicLoopInt = BindInt(bbLoop, "benchint");
var basicLoopFloat = BindInt(bbLoop, "benchfloat");
var basicLoopOpt = BindInt(bbLoop, "benchopt");
var basicLoopIntInlined = BindInt(bbLoop, "benchintinlined");

// Ensure cube is dimensioned before RunArray3D executes.
var initMain = asm.GetType("BlitzProgram", throwOnError: true)!.GetMethod("Main", BindingFlags.Public | BindingFlags.Static)!;
initMain.Invoke(null, null);

Measure("baseline-direct-static-int", () => directBaseline(iterations));
Measure("cs-static-int-noinline", () => runCsStaticInt(iterations));
Measure("cs-static-float-noinline", () => runCsStaticFloat(iterations));
Measure("cs-static-optional-noinline", () => runCsStaticOptional(iterations));
Measure("cs-instance-step", () => runCsInstance(iterations));
Measure("bb-call-basic-int", () => runBbCallInt(iterations));
Measure("bb-arrays-3d-read-write", () => runArray3D(iterations));
Measure("basic-loop-cs-static-int-noinline", () => basicLoopInt(iterations));
Measure("basic-loop-cs-static-float-noinline", () => basicLoopFloat(iterations));
Measure("basic-loop-cs-static-optional-noinline", () => basicLoopOpt(iterations));
Measure("basic-loop-cs-static-int-inlined", () => basicLoopIntInlined(iterations));

Console.WriteLine(JsonSerializer.Serialize(new
{
    runtime = RuntimeInformation.FrameworkDescription,
    architecture = RuntimeInformation.ProcessArchitecture.ToString(),
    iterations,
    rounds = 5,
    note = "Hot-loop BASIC/C# interop microbenchmark; median wall time and calling-thread allocated bytes per call.",
    results
}, new JsonSerializerOptions { WriteIndented = true }));

static Func<int, long> Bind(Type type, string method) =>
    type.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<Func<int, long>>();

static Func<int, long> BindInt(Type type, string method)
{
    var fn = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<Func<int, int>>();
    return n => fn(n);
}

void Measure(string name, Func<long> operation)
{
    long checksum = 0;
    // Warm up JIT.
    checksum += operation();
    checksum += operation();
    var timings = new double[5];
    var allocations = new double[5];
    for (var round = 0; round < timings.Length; round++)
    {
        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        var before = Stopwatch.GetTimestamp();
        checksum += operation();
        var elapsed = Stopwatch.GetTimestamp() - before;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        timings[round] = elapsed * (1_000_000_000.0 / Stopwatch.Frequency) / iterations;
        allocations[round] = (double)bytes / iterations;
    }
    Array.Sort(timings);
    Array.Sort(allocations);
    results.Add(new
    {
        name,
        median_nanoseconds_per_call = Math.Round(timings[2], 3),
        median_allocated_bytes_per_call = Math.Round(allocations[2], 3),
        checksum
    });
}

static class DirectBaseline
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Add(int a, int b) => a + b;
    public static long RunInt(int n)
    {
        int acc = 0;
        for (int i = 0; i < n; i++) acc = Add(acc, i & 7);
        return acc;
    }
}
