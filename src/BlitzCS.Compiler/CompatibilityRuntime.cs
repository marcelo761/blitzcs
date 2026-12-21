namespace BlitzCS.Compiler;

// This runtime is emitted with the program, keeping BasicCompiler.Compile self-contained.
internal static class CompatibilityRuntime
{
    internal const string Source = """
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static int __BlitzAbs(int value) => value >= 0 ? value : unchecked(-value);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static float __BlitzAbs(float value) => System.MathF.Abs(value);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static int __BlitzSgn(int value) => value > 0 ? 1 : value < 0 ? -1 : 0;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static float __BlitzSgn(float value) => value > 0 ? 1f : value < 0 ? -1f : 0f;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static int __BlitzInteger(int value) => value;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] internal static int __BlitzInteger(float value)
    {
        var rounded = System.MathF.Round(value, System.MidpointRounding.ToEven);
        // x87's indefinite integer for NaN, infinity and out-of-range conversion.
        return !float.IsFinite(rounded) || rounded >= 2147483648f || rounded < -2147483648f
            ? int.MinValue : (int)rounded;
    }
    internal static int __BlitzInteger(string value)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value ?? "", @"^[\t\n\v\f\r ]*[+-]?[0-9]+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success) return 0;
        var text = match.Value.TrimStart();
        var negative = text[0] == '-';
        var index = text[0] is '+' or '-' ? 1 : 0;
        long result = 0;
        for (; index < text.Length; index++)
        {
            result = result * 10 + (text[index] - '0');
            if (!negative && result >= int.MaxValue) return int.MaxValue;
            if (negative && result >= 2147483648L) return int.MinValue;
        }
        return negative ? (int)-result : (int)result;
    }
    // Original Blitz3D x87 fcompp/fnstsw/sahf comparisons treat unordered NaN as ZF=1, CF=1:
    // =, >, >= are true; <>, <, <= are false.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool __BlitzFloatEq(float left, float right) => !(left < right || left > right);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool __BlitzFloatNe(float left, float right) => left < right || left > right;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool __BlitzFloatGt(float left, float right) => !(left <= right);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool __BlitzFloatGe(float left, float right) => !(left < right);
    // Single-byte unsigned CP1252 comparison matching original Blitz3D string ordering.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static int __BlitzByte(char ch) => ch <= 0xFF ? ch : ch switch
    {
        '\u20AC' => 0x80, '\u201A' => 0x82, '\u0192' => 0x83, '\u201E' => 0x84,
        '\u2026' => 0x85, '\u2020' => 0x86, '\u2021' => 0x87, '\u02C6' => 0x88,
        '\u2030' => 0x89, '\u0160' => 0x8A, '\u2039' => 0x8B, '\u0152' => 0x8C,
        '\u017D' => 0x8E, '\u2018' => 0x91, '\u2019' => 0x92, '\u201C' => 0x93,
        '\u201D' => 0x94, '\u2022' => 0x95, '\u2013' => 0x96, '\u2014' => 0x97,
        '\u02DC' => 0x98, '\u2122' => 0x99, '\u0161' => 0x9A, '\u203A' => 0x9B,
        '\u0153' => 0x9C, '\u017E' => 0x9E, '\u0178' => 0x9F,
        _ => ch
    };
    internal sealed class __BlitzCp1252Encoding : System.Text.Encoding
    {
        internal static readonly __BlitzCp1252Encoding Instance = new();
        public override int CodePage => 1252;
        public override int GetByteCount(char[] chars, int index, int count) => count;
        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            for (var i = 0; i < charCount; i++)
            {
                var mapped = __BlitzByte(chars[charIndex + i]);
                bytes[byteIndex + i] = mapped <= 0xFF ? (byte)mapped : (byte)'?';
            }
            return charCount;
        }
        public override int GetCharCount(byte[] bytes, int index, int count) => count;
        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            for (var i = 0; i < byteCount; i++)
            {
                var b = bytes[byteIndex + i];
                chars[charIndex + i] = b switch
                {
                    0x80 => '\u20AC', 0x82 => '\u201A', 0x83 => '\u0192', 0x84 => '\u201E',
                    0x85 => '\u2026', 0x86 => '\u2020', 0x87 => '\u2021', 0x88 => '\u02C6',
                    0x89 => '\u2030', 0x8A => '\u0160', 0x8B => '\u2039', 0x8C => '\u0152',
                    0x8E => '\u017D', 0x91 => '\u2018', 0x92 => '\u2019', 0x93 => '\u201C',
                    0x94 => '\u201D', 0x95 => '\u2022', 0x96 => '\u2013', 0x97 => '\u2014',
                    0x98 => '\u02DC', 0x99 => '\u2122', 0x9A => '\u0161', 0x9B => '\u203A',
                    0x9C => '\u0153', 0x9E => '\u017E', 0x9F => '\u0178',
                    _ => (char)b
                };
            }
            return byteCount;
        }
        public override int GetMaxByteCount(int charCount) => charCount;
        public override int GetMaxCharCount(int byteCount) => byteCount;
    }
    internal static int __BlitzCompareString(string left, string right)
    {
        left ??= "";
        right ??= "";
        var count = System.Math.Min(left.Length, right.Length);
        for (var i = 0; i < count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a == b) continue;
            return __BlitzByte(a) - __BlitzByte(b);
        }
        return left.Length - right.Length;
    }
    internal static float __BlitzFloat(string value)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value ?? "", @"^[\t\n\v\f\r ]*[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return match.Success && double.TryParse(match.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? (float)number : 0f;
    }
    internal static string __BlitzString(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal static string __BlitzString(float value)
    {
        if (float.IsNaN(value)) return "NaN";
        if (float.IsPositiveInfinity(value)) return "Infinity";
        if (float.IsNegativeInfinity(value)) return "-Infinity";
        var negative = float.IsNegative(value);
        var scientific = System.MathF.Abs(value).ToString("E5", System.Globalization.CultureInfo.InvariantCulture);
        var e = scientific.IndexOf('E');
        var digits = scientific[..e].Replace(".", "");
        var exponent = int.Parse(scientific[(e + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        var dec = exponent + 1;
        string text;
        if (dec <= -3 || dec > 8)
        {
            var tail = digits[1..].TrimEnd('0');
            // The original MSVC _gcvt retains the decimal point even without a fractional digit.
            text = digits[..1] + "." + tail + "e" + (exponent < 0 ? "-" : "+") + System.Math.Abs(exponent).ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            text = dec <= 0 ? "0." + new string('0', -dec) + digits
                : dec < 6 ? digits[..dec] + "." + digits[dec..]
                : digits + new string('0', dec - 6) + ".0";
            while (text.EndsWith("0", System.StringComparison.Ordinal) && text[^2] != '.') text = text[..^1];
        }
        return negative ? "-" + text : text;
    }
""";
}
