using System.Text;
using BlitzCS.Compiler;
using Xunit;

namespace BlitzCS.Compiler.Tests;

public class DifferentialParityRegressionTests
{
    [Theory]
    [InlineData("2147483647", 2147483647)]
    [InlineData("2147483648", 2147483647)]
    [InlineData("-2147483648", -2147483648)]
    [InlineData("-2147483649", -2147483648)]
    [InlineData("4294967295", 2147483647)]
    [InlineData("4294967296", 2147483647)]
    [InlineData("999999999999999999999999", 2147483647)]
    [InlineData("-999999999999999999999999", -2147483648)]
    [InlineData("00000000000000000000042abc", 42)]
    [InlineData("  -12xyz", -12)]
    public void IntFromStringSaturatesAtSigned32BitBounds(string input, int expected)
    {
        var source = $$"""
            Const folded% = Int("{{input}}")
            Local text$ = "{{input}}"
            Global r1% = Int(text)
            Global r2% = folded
            """;
        ArrayCompilerTests.WithAssembly(source, assembly =>
        {
            var bb = assembly.GetType("BB")!;
            Assert.Equal(expected, bb.GetField("r1")!.GetValue(null));
            Assert.Equal(expected, bb.GetField("r2")!.GetValue(null));
        });
    }

    [Fact]
    public void FloatComparisonsMatchBlitz3dUnorderedNaNBehavior()
    {
        const string source = """
            Local z# = 0.0
            Local n# = z / z
            Local p# = 1.0
            Local m# = -1.0
            Global calls% = 0
            Function Side#(v#)
              calls = calls + 1
              Return v
            End Function
            Global mask% = 0
            If n = n Then mask = mask Or 1
            If n <> n Then mask = mask Or 2
            If n < n Then mask = mask Or 4
            If n > n Then mask = mask Or 8
            If n <= n Then mask = mask Or 16
            If n >= n Then mask = mask Or 32
            If n = p Then mask = mask Or 64
            If n <> p Then mask = mask Or 128
            If n < p Then mask = mask Or 256
            If n > p Then mask = mask Or 512
            If n <= p Then mask = mask Or 1024
            If n >= p Then mask = mask Or 2048
            If p = n Then mask = mask Or 4096
            If p <> n Then mask = mask Or 8192
            If p < n Then mask = mask Or 16384
            If p > n Then mask = mask Or 32768
            If p <= n Then mask = mask Or 65536
            If p >= n Then mask = mask Or 131072
            Global infOk% = ((p / z) = (p / z)) And ((p / z) > p) And ((m / z) < m)
            Global sideEq% = (Side(n) = Side(p))
            Global sideCalls% = calls
            """;
        ArrayCompilerTests.WithAssembly(source, assembly =>
        {
            var bb = assembly.GetType("BB")!;
            // For each of (n,n), (n,p), (p,n): = (1), > (8), >= (32) are true; <>, <, <= are false.
            var expectedMask = (1 | 8 | 32) | ((1 | 8 | 32) << 6) | ((1 | 8 | 32) << 12);
            Assert.Equal(expectedMask, bb.GetField("mask")!.GetValue(null));
            Assert.Equal(1, bb.GetField("infok")!.GetValue(null));
            Assert.Equal(1, bb.GetField("sideeq")!.GetValue(null));
            Assert.Equal(2, bb.GetField("sidecalls")!.GetValue(null));
        });
    }

    [Fact]
    public void StringOrderingComparesUnsignedCp1252Bytes()
    {
        const string source = """
            Const euro$ = "\u20AC"
            Const nbsp$ = "\u00A0"
            Const ydia$ = "\u00FF"
            Const eLower$ = "\u00E9"
            Const eUpper$ = "\u00C9"
            Const undef81$ = "\u0081"
            Const folded% = (euro < ydia) + (euro < nbsp) * 2 + (euro > "z") * 4 + (eUpper < eLower) * 8 + (euro < undef81) * 16 + (undef81 < nbsp) * 32
            Local a$ = euro
            Local b$ = ydia
            Local c$ = nbsp
            Local d$ = undef81
            Global foldedResult% = folded
            Global runtimeResult% = (a < b) + (a < c) * 2 + (a > "z") * 4 + (eUpper < eLower) * 8 + (a < d) * 16 + (d < c) * 32
            Global eqDistinct% = (a <> b) + (a <> d) * 2 + (a = a) * 4
            """;
        // Replace \uXXXX with actual Unicode characters so BlitzBasic sees real literal characters.
        var expanded = source
            .Replace("\\u20AC", "\u20AC")
            .Replace("\\u00A0", "\u00A0")
            .Replace("\\u00FF", "\u00FF")
            .Replace("\\u00E9", "\u00E9")
            .Replace("\\u00C9", "\u00C9")
            .Replace("\\u0081", "\u0081");
        ArrayCompilerTests.WithAssembly(expanded, assembly =>
        {
            var bb = assembly.GetType("BB")!;
            Assert.Equal(63, bb.GetField("foldedresult")!.GetValue(null));
            Assert.Equal(63, bb.GetField("runtimeresult")!.GetValue(null));
            Assert.Equal(7, bb.GetField("eqdistinct")!.GetValue(null));
        });
    }

    [Fact]
    public void ReadSourceFilePreservesUtf8AndLosslessCp1252()
    {
        var temp = Path.Combine(Path.GetTempPath(), "blitzcs-enc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var utf8Path = Path.Combine(temp, "utf8.bb");
            File.WriteAllText(utf8Path, "Print \"Olá 🌱\"", new UTF8Encoding(false));
            Assert.Equal("Print \"Olá 🌱\"", BasicCompiler.ReadSourceFile(utf8Path));

            var bomPath = Path.Combine(temp, "bom.bb");
            File.WriteAllText(bomPath, "Print \"Olá\"", new UTF8Encoding(true));
            Assert.Equal("Print \"Olá\"", BasicCompiler.ReadSourceFile(bomPath));

            var cp1252Path = Path.Combine(temp, "cp1252.bb");
            File.WriteAllBytes(cp1252Path, [
                (byte)'"', 0x80, 0x81, 0x8D, 0x8F, 0x90, 0x9D, 0xE9, 0xFF, (byte)'"'
            ]);
            Assert.Equal("\"\u20AC\u0081\u008D\u008F\u0090\u009D\u00E9\u00FF\"", BasicCompiler.ReadSourceFile(cp1252Path));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
