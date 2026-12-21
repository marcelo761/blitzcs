using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Blitz3DCS.Audio.Tests.Fmod375Parity;

/// <summary>
/// Runs each *.fmod script against Blitz3DCS.Audio.Fmod375 and compares every line with *.expected, which
/// tools/Fmod375Oracle/oracle.exe recorded from the original fmod.dll 3.75. The script language is the oracle's.
/// </summary>
[Collection(Fmod375Collection.Name)]
public sealed class ParityTests
{
    private static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "Fmod375");

    public static TheoryData<string> Scripts()
    {
        var data = new TheoryData<string>();
        foreach (var script in System.IO.Directory.GetFiles(Directory, "*.fmod").OrderBy(p => p, StringComparer.Ordinal))
            data.Add(Path.GetFileNameWithoutExtension(script));
        return data;
    }

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Script_matches_the_original_fmod_dll(string name)
    {
        if (!FmodCoreAvailable()) return;
        var expected = File.ReadAllLines(Path.Combine(Directory, name + ".expected"));
        var actual = ScriptRunner.Run(Path.Combine(Directory, name + ".fmod"));
        var differences = new List<string>();
        for (var i = 0; i < Math.Max(expected.Length, actual.Count); i++)
        {
            var want = i < expected.Length ? expected[i] : "<missing>";
            var got = i < actual.Count ? actual[i] : "<missing>";
            if (!ScriptRunner.Same(want, got)) differences.Add($"line {i + 1}:\n  original {want}\n  blitzcs  {got}");
        }
        Assert.True(differences.Count == 0, $"{name}.fmod differs from fmod.dll 3.75 on {differences.Count} lines:\n" + string.Join("\n", differences));
    }

    [Fact]
    public void Every_fmod_dll_export_is_implemented_with_its_arity()
    {
        var methods = typeof(Fmod375).GetMethods().GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First());
        var missing = new List<string>();
        foreach (var (export, signature) in Fmod375.Exports)
        {
            var arity = signature.Parameters.Length == 0 ? 0 : signature.Parameters.Split(' ').Length;
            if (!methods.TryGetValue(export, out var method) || method.GetParameters().Length != arity) missing.Add(export);
        }
        Assert.Equal(232, Fmod375.Exports.Count);
        Assert.Empty(missing);
    }

    internal static bool FmodCoreAvailable()
    {
        if (NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, "fmodcore.dll"), out var library) ||
            NativeLibrary.TryLoad("fmodcore", typeof(Fmod375).Assembly, null, out library))
        {
            NativeLibrary.Free(library);
            return true;
        }
        Assert.False(OperatingSystem.IsWindows(), "Windows audio tests require the bundled FMOD Core library.");
        return false;
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Fmod375Collection
{
    public const string Name = "Fmod375 (process-wide state)";
}

internal static class ScriptRunner
{
    private sealed class Buffer
    {
        public char Kind;
        public int Count;
        public byte[] Data = [];
    }

    private static int[] _peak = new int[2];
    private static int _peakBlocks;

    internal static List<string> Run(string script)
    {
        var output = new List<string>();
        var buffers = new Dictionary<string, Buffer>(StringComparer.Ordinal);
        var variables = new Dictionary<string, int>(StringComparer.Ordinal);
        var previous = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Path.GetDirectoryName(script)!;
        var peak = Fmod375.RegisterCallback(new Fmod375DspCallback(Peak));
        try
        {
            var repeat = 1;
            foreach (var raw in File.ReadAllLines(script))
            {
                var tokens = Tokens(raw);
                if (tokens.Count == 0) continue;
                var word = tokens[0].Text;
                if (word == "sleep") { Thread.Sleep(int.Parse(tokens[1].Text, CultureInfo.InvariantCulture)); continue; }
                if (word == "repeat") { repeat = int.Parse(tokens[1].Text, CultureInfo.InvariantCulture); continue; }
                if (word == "peak")
                {
                    lock (_peak) output.Add($"peak blocks={_peakBlocks} left={_peak[0]} right={_peak[1]}");
                    lock (_peak) { _peak = new int[2]; _peakBlocks = 0; }
                    continue;
                }
                if (word == "file")
                {
                    var path = tokens[2].Text;
                    if (!File.Exists(path)) { output.Add($"file {path} -> missing"); continue; }
                    buffers[tokens[1].Text] = new Buffer { Kind = 'b', Count = 0, Data = [.. File.ReadAllBytes(path), 0] };
                    continue;
                }
                var quiet = word.StartsWith('!');
                if (quiet) word = word[1..];
                var nonzero = word.StartsWith('~');
                if (nonzero) word = word[1..];
                var index = 1;
                string? target = null;
                if (word.StartsWith('$'))
                {
                    target = word[1..];
                    word = tokens[2].Text;
                    index = 3;
                }
                if (!Fmod375.Exports.TryGetValue(word, out var signature)) { output.Add($"{word} -> unknown"); continue; }
                var args = new List<object?>();
                var used = new List<(string Name, Buffer Buffer)>();
                for (; index < tokens.Count; index++)
                {
                    var (text, quoted) = tokens[index];
                    if (quoted) args.Add(text);
                    else if (text == "@peak") args.Add(peak);
                    else if (text.StartsWith('$')) args.Add(variables.GetValueOrDefault(text[1..]));
                    else if (text.StartsWith('&'))
                    {
                        var colon = text.IndexOf(':');
                        var name = colon < 0 ? text[1..] : text[1..colon];
                        if (!buffers.TryGetValue(name, out var buffer))
                        {
                            var count = int.Parse(text[(colon + 2)..], CultureInfo.InvariantCulture);
                            buffer = new Buffer { Kind = text[colon + 1], Count = count, Data = new byte[count * 4 + 4] };
                            buffers[name] = buffer;
                        }
                        used.Add((name, buffer));
                        args.Add(buffer.Data);
                    }
                    else if (text.Length > 1 && text.EndsWith('f') && !text.StartsWith("0x", StringComparison.Ordinal))
                        args.Add(float.Parse(text[..^1], CultureInfo.InvariantCulture));
                    else args.Add(ParseInt(text));
                }
                var arity = signature.Parameters.Length == 0 ? 0 : signature.Parameters.Split(' ').Length;
                if (args.Count != arity) { output.Add($"{word} -> argc {args.Count} expected {arity}"); continue; }
                object? result = null;
                for (var r = 0; r < repeat; r++) result = Dispatch.Invoke(word, [.. args]);
                repeat = 1;
                var error = Fmod375.FSOUND_GetError();
                if (target is not null) variables[target] = result as int? ?? 0;
                if (quiet) continue;
                var line = new StringBuilder($"{word} -> ");
                line.Append(signature.Result switch
                {
                    "V" => "void",
                    "F" => G6((float)result!),
                    "B" => ((sbyte)(int)result!).ToString(CultureInfo.InvariantCulture),
                    "U" => ((uint)(int)result!).ToString(CultureInfo.InvariantCulture),
                    "S" => result is string s ? $"\"{s}\"" : "null",
                    "P" => (int)result! != 0 ? "ptr" : "null",
                    _ => nonzero && (int)result! != 0 ? "nz" : ((int)result!).ToString(CultureInfo.InvariantCulture),
                });
                line.Append($" err={error}");
                foreach (var (name, buffer) in used) line.Append(' ').Append(Print(name, buffer));
                output.Add(line.ToString());
            }
        }
        finally
        {
            Fmod375.FSOUND_Close();
            Environment.CurrentDirectory = previous;
        }
        return output;
    }

    private static void Peak(Span<short> stereo16, int userdata)
    {
        lock (_peak)
        {
            for (var i = 0; i < stereo16.Length; i++)
                _peak[i & 1] = Math.Max(_peak[i & 1], Math.Abs((int)stereo16[i]));
            _peakBlocks++;
        }
    }

    private static int ParseInt(string text)
    {
        var negative = text.StartsWith('-');
        var body = negative ? text[1..] : text;
        long value = body.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.Parse(body[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : long.Parse(body, CultureInfo.InvariantCulture);
        return unchecked((int)(negative ? -value : value));
    }

    private static List<(string Text, bool Quoted)> Tokens(string line)
    {
        var tokens = new List<(string, bool)>();
        var i = 0;
        while (true)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            if (i >= line.Length || line[i] == '#') return tokens;
            if (line[i] == '"')
            {
                var end = line.IndexOf('"', i + 1);
                if (end < 0) end = line.Length;
                tokens.Add((line[(i + 1)..end], true));
                i = end + 1;
            }
            else
            {
                var start = i;
                while (i < line.Length && line[i] is not (' ' or '\t')) i++;
                tokens.Add((line[start..i], false));
            }
        }
    }

    private static string Print(string name, Buffer buffer)
    {
        var text = new StringBuilder($"&{name}=");
        if (buffer.Kind == 'b')
        {
            for (var i = 0; i < buffer.Count; i++) text.Append(i == 0 ? "" : ",").Append(buffer.Data[i]);
            return text.ToString();
        }
        if (buffer.Kind == 's')
        {
            var end = Array.IndexOf(buffer.Data, (byte)0);
            return text.Append('"').Append(Encoding.Latin1.GetString(buffer.Data, 0, end < 0 ? buffer.Data.Length : end)).Append('"').ToString();
        }
        for (var i = 0; i < buffer.Count; i++)
        {
            if (i > 0) text.Append(',');
            var bits = BitConverter.ToInt32(buffer.Data, i * 4);
            text.Append(buffer.Kind switch
            {
                'f' => G6(BitConverter.Int32BitsToSingle(bits)),
                'u' => ((uint)bits).ToString(CultureInfo.InvariantCulture),
                'p' => bits != 0 ? "nz" : "0",
                _ => bits.ToString(CultureInfo.InvariantCulture),
            });
        }
        return text.ToString();
    }

    /// <summary>printf("%.6g").</summary>
    internal static string G6(float value) =>
        ((double)value).ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e", StringComparison.Ordinal);

    /// <summary>Lines match exactly, except timing-dependent CPU usage and float-vs-int mixer peak/level outputs (2% at most).</summary>
    internal static bool Same(string expected, string actual)
    {
        if (expected == actual) return true;
        if (expected.StartsWith("FSOUND_GetCPUUsage -> ", StringComparison.Ordinal) && actual.StartsWith("FSOUND_GetCPUUsage -> ", StringComparison.Ordinal))
        {
            var eParts = expected.Split(' ');
            var aParts = actual.Split(' ');
            return eParts.Length == 4 && aParts.Length == 4 && eParts[3] == aParts[3]
                && float.TryParse(eParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ev)
                && float.TryParse(aParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var av)
                && float.IsFinite(ev) && float.IsFinite(av) && ev is >= 0 and <= 100 && av is >= 0 and <= 100;
        }
        if (expected.StartsWith("FSOUND_GetCurrentLevels -> 1 err=0 ", StringComparison.Ordinal)
            && actual.StartsWith("FSOUND_GetCurrentLevels -> 1 err=0 ", StringComparison.Ordinal))
        {
            static float[] Pair(string line) =>
                line.Split(' ').Where(p => p.StartsWith("&l=", StringComparison.Ordinal) || p.StartsWith("&r=", StringComparison.Ordinal))
                    .Select(p => float.Parse(p[(p.IndexOf('=') + 1)..], CultureInfo.InvariantCulture)).ToArray();
            var wantLevels = Pair(expected);
            var gotLevels = Pair(actual);
            return wantLevels.Length == 2 && gotLevels.Length == 2
                && wantLevels.Zip(gotLevels).All(pair => Math.Abs(pair.First - pair.Second) <= Math.Max(0.005f, Math.Abs(pair.First) * 0.02f));
        }
        if (!expected.StartsWith("peak ", StringComparison.Ordinal) || !actual.StartsWith("peak ", StringComparison.Ordinal)) return false;
        static int[] Levels(string line) =>
            line.Split(' ').Where(p => p.StartsWith("left=", StringComparison.Ordinal) || p.StartsWith("right=", StringComparison.Ordinal))
                .Select(p => int.Parse(p[(p.IndexOf('=') + 1)..], CultureInfo.InvariantCulture)).ToArray();
        var want = Levels(expected);
        var got = Levels(actual);
        return want.Length == got.Length && want.Zip(got).All(pair => Math.Abs(pair.First - pair.Second) <= Math.Max(64, pair.First / 50));
    }
}
