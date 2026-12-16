using System.Buffers.Binary;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using BlitzCS.BinaryCompiler;
using BlitzCS.BinaryCompiler.Runtime;
using BlitzCS.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BlitzCS.CLI;

internal sealed record UserLibFunctionDeclaration(
    string BasicName,
    string ExportName,
    string LibraryPath,
    ExternalValueType ReturnType,
    IReadOnlyList<ExternalValueType> ParameterTypes,
    string SourceDeclsPath,
    int Line,
    IReadOnlyList<bool>? PointerParameters = null,
    bool IsWin32SystemDll = false,
    string? Win32SystemDllName = null,
    IReadOnlyList<object>? Defaults = null,
    bool LibraryExists = true,
    bool IsAutoDiscovered = false);

internal static partial class UserLibResolver
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly HashSet<string> Win32SystemDllNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "user32.dll", "kernel32.dll", "gdi32.dll", "advapi32.dll", "winmm.dll", "ole32.dll", "wsock32.dll", "ws2_32.dll",
        "shell32.dll", "comdlg32.dll", "version.dll", "oleaut32.dll", "shlwapi.dll", "imm32.dll", "ntdll.dll"
    };

    [GeneratedRegex(@"^\.lib\s+""([^""]*)""\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LibDirectiveRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)([%#$]?)\s*\((.*)\)\s*(?::\s*""([^""]+)"")?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex FunctionDeclRegex();

    [GeneratedRegex(@"^\s*([A-Za-z_][A-Za-z0-9_]*)([%#$]?)(\*?)(?:\s*=\s*(.+?))?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterDeclRegex();

    internal static IReadOnlyList<string> DiscoverDeclsFiles(string sourcePath, IEnumerable<string>? excludedPaths = null)
    {
        var programDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
        var excluded = new HashSet<string>(
            (excludedPaths ?? []).Select(Path.GetFullPath),
            PathComparer);
        var seen = new HashSet<string>(excluded, PathComparer);
        var discovered = new List<string>();

        var directories = new[]
        {
            programDirectory,
            Path.Combine(programDirectory, "userlibs"),
            Path.Combine(AppContext.BaseDirectory, "userlibs")
        };

        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory))
                continue;

            var files = Directory.EnumerateFiles(directory, "*.decls", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.Ordinal);
            foreach (var file in files)
            {
                var fullPath = Path.GetFullPath(file);
                if (seen.Add(fullPath))
                    discovered.Add(fullPath);
            }
        }

        return discovered;
    }

    internal static string? InspectUserLibTarget(
        IReadOnlyList<string> declsPaths,
        string programDirectory,
        string? requestedTarget,
        TextWriter noticeOutput)
    {
        if (declsPaths.Count == 0)
            return requestedTarget;

        var existingLibraries = new HashSet<string>(PathComparer);
        foreach (var declsPath in declsPaths)
        {
            foreach (var decl in ParseDeclsFile(declsPath, programDirectory, programDirectory, isAutoDiscovered: true))
            {
                if (!decl.IsWin32SystemDll && decl.LibraryExists)
                    existingLibraries.Add(decl.LibraryPath);
            }
        }

        if (existingLibraries.Count == 0)
            return requestedTarget;

        var x86 = new List<string>();
        var x64 = new List<string>();
        var other = new List<(string FileName, string Description)>();

        foreach (var libraryPath in existingLibraries.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var inspected = TargetCapabilities.InspectBinary(libraryPath);
            var fileName = Path.GetFileName(libraryPath);
            switch (inspected.Format)
            {
                case BinaryModuleFormat.Pe32X86:
                    x86.Add(fileName);
                    break;
                case BinaryModuleFormat.Pe32PlusX64:
                    x64.Add(fileName);
                    break;
                default:
                    other.Add((fileName, inspected.Description));
                    break;
            }
        }

        if (x86.Count > 0 && x64.Count > 0)
        {
            throw new ArgumentException(
                $"Conflicting userlib architectures: cannot combine 32-bit PE32 x86 ({string.Join(", ", x86)}) with 64-bit PE32+ x64 ({string.Join(", ", x64)}). All native userlib DLLs must target the same architecture.");
        }

        CompilationTarget? explicitTarget = requestedTarget is null ? null : TargetCapabilities.ParseTarget(requestedTarget);
        if (other.Count > 0 && (explicitTarget is null || explicitTarget.Value.IsWindows()))
        {
            var (fileName, description) = other[0];
            throw new ArgumentException($"Userlib '{fileName}' has unsupported native format '{description}' for Windows.");
        }

        if (requestedTarget is not null)
            return requestedTarget;

        if (x86.Count > 0)
        {
            noticeOutput.WriteLine(
                $"info: auto-selected target Win32 (windows-x86) because all native userlib DLLs are 32-bit PE32 x86 ({string.Join(", ", x86)}).");
            return CompilationTarget.Win32.CanonicalName();
        }

        return null;
    }

    internal static IReadOnlyList<UserLibFunctionDeclaration> ParseDeclsFile(
        string declsPath,
        string fallbackLibraryDirectory,
        string? programDirectory = null,
        bool isAutoDiscovered = false)
    {
        declsPath = Path.GetFullPath(declsPath);
        if (!File.Exists(declsPath))
            throw new FileNotFoundException($"Userlib declaration file '{Path.GetFileName(declsPath)}' does not exist.", declsPath);

        var declsDirectory = Path.GetDirectoryName(declsPath)!;
        var results = new List<UserLibFunctionDeclaration>();
        string? currentLibraryPath = null;
        var ignoreCurrentLib = false;
        var currentIsWin32Sys = false;
        string? currentWin32SysName = null;
        var currentLibraryExists = false;

        var lines = File.ReadAllLines(declsPath, Encoding.Latin1);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = StripComment(lines[i]).Trim();
            if (line.Length == 0)
                continue;

            var libMatch = LibDirectiveRegex().Match(line);
            if (libMatch.Success)
            {
                var libName = libMatch.Groups[1].Value.Trim();
                if (string.IsNullOrWhiteSpace(libName))
                {
                    ignoreCurrentLib = true;
                    currentLibraryPath = null;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = false;
                    continue;
                }

                ignoreCurrentLib = false;
                var normalizedLib = libName.Replace('\\', Path.DirectorySeparatorChar);
                var hasDirectory = libName.Contains('/') || libName.Contains('\\');
                var libFileName = Path.GetFileName(normalizedLib);
                var candidateInDeclsDir = Path.GetFullPath(normalizedLib, declsDirectory);
                var candidateInProgramDir = programDirectory is not null
                    ? Path.GetFullPath(normalizedLib, programDirectory)
                    : null;
                var candidateInCatalogDir = Path.GetFullPath(normalizedLib, fallbackLibraryDirectory);

                if (File.Exists(candidateInDeclsDir))
                {
                    currentLibraryPath = candidateInDeclsDir;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = true;
                }
                else if (candidateInProgramDir is not null && File.Exists(candidateInProgramDir))
                {
                    currentLibraryPath = candidateInProgramDir;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = true;
                }
                else if (File.Exists(candidateInCatalogDir))
                {
                    currentLibraryPath = candidateInCatalogDir;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = true;
                }
                else if (!hasDirectory && Win32SystemDllNames.Contains(libFileName))
                {
                    currentLibraryPath = libName;
                    currentIsWin32Sys = true;
                    currentWin32SysName = libName;
                    currentLibraryExists = true;
                }
                else
                {
                    currentLibraryPath = isAutoDiscovered ? candidateInDeclsDir : candidateInCatalogDir;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = false;
                }
                continue;
            }

            if (ignoreCurrentLib)
                continue;

            var fnMatch = FunctionDeclRegex().Match(line);
            if (!fnMatch.Success)
                throw new ArgumentException($"{declsPath}({i + 1}): invalid .decls declaration '{line}'.");

            if (currentLibraryPath is null)
                throw new ArgumentException($"{declsPath}({i + 1}): declaration '{fnMatch.Groups[1].Value}' appears before a .lib directive.");

            var basicName = fnMatch.Groups[1].Value;
            var returnTag = fnMatch.Groups[2].Value;
            var rawParams = fnMatch.Groups[3].Value;
            var exportSpec = fnMatch.Groups[4].Success ? fnMatch.Groups[4].Value : basicName;

            var returnType = returnTag switch
            {
                "%" => ExternalValueType.Integer,
                "#" => ExternalValueType.Float,
                "$" => ExternalValueType.String,
                "" => ExternalValueType.Void,
                _ => throw new ArgumentException($"{declsPath}({i + 1}): unsupported return type tag '{returnTag}' on '{basicName}'.")
            };

            var paramTypes = new List<ExternalValueType>();
            var pointerFlags = new List<bool>();
            var defaultValues = new List<object>();
            var hasOptional = false;
            if (!string.IsNullOrWhiteSpace(rawParams))
            {
                foreach (var part in SplitParameters(rawParams))
                {
                    var paramMatch = ParameterDeclRegex().Match(part);
                    if (!paramMatch.Success)
                        throw new ArgumentException($"{declsPath}({i + 1}): unsupported parameter '{part.Trim()}' in '{basicName}'.");

                    var paramTag = paramMatch.Groups[2].Value;
                    var isPointer = paramMatch.Groups[3].Value == "*";
                    var paramType = paramTag switch
                    {
                        "%" or "" => ExternalValueType.Integer,
                        "#" => ExternalValueType.Float,
                        "$" => ExternalValueType.String,
                        _ => throw new ArgumentException($"{declsPath}({i + 1}): unsupported parameter tag '{paramTag}' in '{basicName}'.")
                    };
                    if (isPointer)
                        paramType = ExternalValueType.Integer;

                    if (paramMatch.Groups[4].Success)
                    {
                        if (isPointer)
                            throw new ArgumentException($"{declsPath}({i + 1}): pointer parameters cannot declare defaults on '{basicName}'.");
                        hasOptional = true;
                        defaultValues.Add(ParseDefaultValue(paramMatch.Groups[4].Value, paramType, declsPath, i + 1));
                    }
                    else if (hasOptional)
                    {
                        throw new ArgumentException($"{declsPath}({i + 1}): optional parameters must be trailing on '{basicName}'.");
                    }

                    pointerFlags.Add(isPointer);
                    paramTypes.Add(paramType);
                }
            }

            results.Add(new UserLibFunctionDeclaration(
                basicName,
                exportSpec,
                currentLibraryPath,
                returnType,
                paramTypes,
                declsPath,
                i + 1,
                PointerParameters: pointerFlags.Any(p => p) ? pointerFlags : null,
                IsWin32SystemDll: currentIsWin32Sys,
                Win32SystemDllName: currentWin32SysName,
                Defaults: defaultValues.Count > 0 ? defaultValues : null,
                LibraryExists: currentLibraryExists,
                IsAutoDiscovered: isAutoDiscovered));
        }

        return results;
    }

    internal static string GenerateDirectNativeBindings(
        IReadOnlyList<UserLibFunctionDeclaration> declarations,
        string stagingDirectory,
        string? nativeRuntimeFileName = null,
        string? nativeRuntimeSha256 = null)
    {
        var sourceText = GenerateDirectNativeBindingsSource(declarations, nativeRuntimeFileName, nativeRuntimeSha256);
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToList();
        if (nativeRuntimeFileName is not null)
            trusted.Add(MetadataReference.CreateFromFile(typeof(NativeBlitzCommandLibrary).Assembly.Location));

        var syntaxTree = CSharpSyntaxTree.ParseText(sourceText, new CSharpParseOptions(LanguageVersion.CSharp12));
        var compilation = CSharpCompilation.Create(
            "BlitzCS.NativeUserLibBindings",
            [syntaxTree],
            trusted,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

        var output = Path.Combine(stagingDirectory, "BlitzCS.NativeUserLibBindings.dll");
        var emit = compilation.Emit(output);
        if (!emit.Success)
        {
            var message = string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
            throw new InvalidOperationException("Direct native userlib binding generation failed:" + Environment.NewLine + message);
        }

        return output;
    }

    internal static string GenerateDirectNativeBindingsSource(
        IReadOnlyList<UserLibFunctionDeclaration> declarations,
        string? nativeRuntimeFileName = null,
        string? nativeRuntimeSha256 = null)
    {
        if ((nativeRuntimeFileName is null) != (nativeRuntimeSha256 is null))
            throw new ArgumentException("Native runtime filename and SHA-256 must be supplied together.");

        var source = new StringBuilder();
        source.AppendLine("using System.Runtime.InteropServices;");
        source.AppendLine("namespace BlitzCS.NativeUserLibBindings;");
        source.AppendLine("public static class DirectUserLibs");
        source.AppendLine("{");
        if (nativeRuntimeFileName is not null)
        {
            source.AppendLine($"    private static readonly global::BlitzCS.BinaryCompiler.Runtime.NativeBlitzCommandLibrary NativeLibrary = global::BlitzCS.BinaryCompiler.Runtime.NativeBlitzCommandLibrary.For(typeof(DirectUserLibs).Assembly, \"{Escape(Path.GetFileName(nativeRuntimeFileName))}\", \"{Escape(nativeRuntimeSha256!)}\");");
        }

        var exportCache = new Dictionary<string, IReadOnlyList<string>?>(PathComparer);
        for (var i = 0; i < declarations.Count; i++)
        {
            var decl = declarations[i];
            var dllName = Escape(Path.GetFileName(decl.LibraryPath));
            IReadOnlyList<string>? exports = null;
            if (!decl.IsWin32SystemDll && decl.LibraryExists)
            {
                if (!exportCache.TryGetValue(decl.LibraryPath, out exports))
                {
                    exports = TryReadPeExportNames(decl.LibraryPath);
                    exportCache[decl.LibraryPath] = exports;
                }
            }
            var (resolvedEntry, exactSpelling) = ResolvePeExportName(decl.ExportName, exports);
            var entryPoint = Escape(resolvedEntry);
            var convention = resolvedEntry.StartsWith('_') && resolvedEntry.Contains('@')
                ? "CallingConvention.StdCall"
                : "CallingConvention.Winapi";
            var returnType = CsType(decl.ReturnType);
            var paramList = string.Join(", ", decl.ParameterTypes.Select((t, idx) =>
                t == ExternalValueType.String
                    ? $"[MarshalAs(UnmanagedType.LPStr)] string a{idx}"
                    : $"{CsType(t)} a{idx}"));
            var argList = string.Join(", ", decl.ParameterTypes.Select((_, idx) => $"a{idx}"));

            source.AppendLine($"    [DllImport(\"{dllName}\", EntryPoint = \"{entryPoint}\", CallingConvention = {convention}, ExactSpelling = {(exactSpelling ? "true" : "false")}, CharSet = CharSet.Ansi)]");
            if (decl.ReturnType == ExternalValueType.String)
                source.AppendLine("    [return: MarshalAs(UnmanagedType.LPStr)]");
            source.AppendLine($"    private static extern {returnType} PInvoke_{i}({paramList});");
            var pointers = nativeRuntimeFileName is null
                ? Array.Empty<int>()
                : decl.PointerParameters?.Select((isPointer, index) => (isPointer, index)).Where(item => item.isPointer).Select(item => item.index).ToArray() ?? [];
            var wrapperName = BinaryBindingGenerator.MethodName(decl.BasicName);
            var wrapperParams = string.Join(", ", decl.ParameterTypes.Select((t, idx) => $"{CsType(t)} a{idx}"));
            if (pointers.Length == 0)
            {
                source.AppendLine($"    public static {returnType} {wrapperName}({wrapperParams}) => PInvoke_{i}({argList});");
                continue;
            }

            var pinvokeArgs = string.Join(", ", decl.ParameterTypes.Select((_, idx) => pointers.Contains(idx)
                ? $"unchecked((int)p{idx}.Address)"
                : $"a{idx}"));
            source.AppendLine($"    public static {returnType} {wrapperName}({wrapperParams})");
            source.AppendLine("    {");
            foreach (var pointer in pointers)
                source.AppendLine($"        using var p{pointer} = NativeLibrary.Pointer(a{pointer});");
            if (decl.ReturnType == ExternalValueType.Void)
            {
                source.AppendLine($"        PInvoke_{i}({pinvokeArgs});");
                foreach (var pointer in pointers)
                    source.AppendLine($"        p{pointer}.Complete();");
            }
            else
            {
                source.AppendLine($"        var result = PInvoke_{i}({pinvokeArgs});");
                foreach (var pointer in pointers)
                    source.AppendLine($"        p{pointer}.Complete();");
                source.AppendLine("        return result;");
            }
            source.AppendLine("    }");
        }

        source.AppendLine("}");
        return source.ToString();
    }

    private static (string EntryPoint, bool ExactSpelling) ResolvePeExportName(
        string requested,
        IReadOnlyList<string>? exports)
    {
        if (exports is null || exports.Count == 0)
            return (requested, false);

        if (exports.Any(name => string.Equals(name, requested, StringComparison.Ordinal)))
            return (requested, true);

        var decorated = exports.Where(name =>
            string.Equals(name, "_" + requested, StringComparison.Ordinal)
            || name.StartsWith("_" + requested + "@", StringComparison.Ordinal)
            || name.StartsWith(requested + "@", StringComparison.Ordinal)).ToArray();

        if (decorated.Length == 1)
            return (decorated[0], true);

        return (requested, false);
    }

    internal static IReadOnlyList<string>? TryReadPeExportNames(string libraryPath)
    {
        try
        {
            var bytes = File.ReadAllBytes(libraryPath);
            using var stream = new MemoryStream(bytes, writable: false);
            using var pe = new PEReader(stream);
            var exportDirectory = pe.PEHeaders.PEHeader?.ExportTableDirectory ?? default;
            if (exportDirectory.RelativeVirtualAddress == 0 || exportDirectory.Size < 40)
                return null;
            if (!TryRvaToFileOffset(pe.PEHeaders, exportDirectory.RelativeVirtualAddress, out var exportOffset)
                || exportOffset + 40 > bytes.Length)
                return null;

            var numberOfNames = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(exportOffset + 24, 4));
            var namesTableRva = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(exportOffset + 32, 4));
            if (numberOfNames <= 0 || namesTableRva == 0
                || !TryRvaToFileOffset(pe.PEHeaders, namesTableRva, out var namesTableOffset)
                || namesTableOffset + (long)numberOfNames * 4 > bytes.Length)
                return null;

            var names = new List<string>(numberOfNames);
            for (var i = 0; i < numberOfNames; i++)
            {
                var nameRva = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(namesTableOffset + i * 4, 4));
                if (!TryRvaToFileOffset(pe.PEHeaders, nameRva, out var nameOffset))
                    continue;
                var end = nameOffset;
                while (end < bytes.Length && bytes[end] != 0)
                    end++;
                if (end > nameOffset)
                    names.Add(Encoding.ASCII.GetString(bytes, nameOffset, end - nameOffset));
            }
            return names;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return null;
        }
    }

    private static bool TryRvaToFileOffset(PEHeaders headers, int rva, out int offset)
    {
        foreach (var section in headers.SectionHeaders)
        {
            var size = Math.Max(section.VirtualSize, section.SizeOfRawData);
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + size)
            {
                offset = section.PointerToRawData + (rva - section.VirtualAddress);
                return offset >= 0;
            }
        }
        offset = 0;
        return false;
    }

    private static IEnumerable<string> SplitParameters(string rawParams)
    {
        var start = 0;
        var inQuotes = false;
        for (var i = 0; i < rawParams.Length; i++)
        {
            if (rawParams[i] == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (rawParams[i] == ',' && !inQuotes)
            {
                yield return rawParams[start..i];
                start = i + 1;
            }
        }
        yield return rawParams[start..];
    }

    private static object ParseDefaultValue(string raw, ExternalValueType type, string declsPath, int line)
    {
        var trimmed = raw.Trim();
        switch (type)
        {
            case ExternalValueType.Integer:
                if (int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var intValue))
                    return intValue;
                break;
            case ExternalValueType.Float:
                if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var floatValue) && float.IsFinite(floatValue))
                    return floatValue;
                break;
            case ExternalValueType.String:
                if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
                    return trimmed[1..^1].Replace("\"\"", "\"");
                break;
        }
        throw new ArgumentException($"{declsPath}({line}): unsupported {type} default '{trimmed}'.");
    }

    private static string StripComment(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
                inQuotes = !inQuotes;
            else if (line[i] == ';' && !inQuotes)
                return line[..i];
        }
        return line;
    }

    private static string CsType(ExternalValueType type) => type switch
    {
        ExternalValueType.Integer => "int",
        ExternalValueType.Float => "float",
        ExternalValueType.String => "string",
        ExternalValueType.Void => "void",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
