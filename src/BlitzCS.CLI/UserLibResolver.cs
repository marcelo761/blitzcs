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
    bool IsAutoDiscovered = false,
    bool IsReplacedByRuntime = false);

internal static partial class UserLibResolver
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Userlibs whose commands the BlitzCS runtime implements (FastText, FastExt, FastPointer). Their DLLs
    /// are never loaded, packaged or used to pick x86, and a declared command the runtime lacks is an error.
    /// </summary>
    internal static readonly HashSet<string> RuntimeReplacedLibraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "FastText.dll", "FastExt.dll", "FastPointer.dll"
    };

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
        var currentReplaced = false;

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
                currentReplaced = false;
                var normalizedLib = libName.Replace('\\', Path.DirectorySeparatorChar);
                var hasDirectory = libName.Contains('/') || libName.Contains('\\');
                var libFileName = Path.GetFileName(normalizedLib);
                var candidateInDeclsDir = Path.GetFullPath(normalizedLib, declsDirectory);
                var candidateInProgramDir = programDirectory is not null
                    ? Path.GetFullPath(normalizedLib, programDirectory)
                    : null;
                var candidateInCatalogDir = Path.GetFullPath(normalizedLib, fallbackLibraryDirectory);

                if (!hasDirectory && RuntimeReplacedLibraries.Contains(libFileName))
                {
                    currentLibraryPath = candidateInDeclsDir;
                    currentIsWin32Sys = false;
                    currentWin32SysName = null;
                    currentLibraryExists = false;
                    currentReplaced = true;
                }
                else if (File.Exists(candidateInDeclsDir))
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
                IsAutoDiscovered: isAutoDiscovered,
                IsReplacedByRuntime: currentReplaced));
        }

        return results;
    }

    internal static string GenerateDirectNativeBindings(
        IReadOnlyList<UserLibFunctionDeclaration> declarations,
        string stagingDirectory,
        string? nativeRuntimeFileName = null,
        string? nativeRuntimeSha256 = null)
    {
        var sourceText = GenerateDirectNativeBindingsSource(
            declarations,
            nativeRuntimeFileName,
            nativeRuntimeSha256,
            marshalManagedPointers: nativeRuntimeFileName is null);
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
        string? nativeRuntimeSha256 = null,
        bool marshalManagedPointers = false)
    {
        if ((nativeRuntimeFileName is null) != (nativeRuntimeSha256 is null))
            throw new ArgumentException("Native runtime filename and SHA-256 must be supplied together.");

        var emitManagedLeaseHelper = marshalManagedPointers && nativeRuntimeFileName is null
            && declarations.Any(d => d.PointerParameters?.Any(p => p) == true);
        var emitManagedFollowupHelper = marshalManagedPointers && nativeRuntimeFileName is null
            && declarations.Any(IsEligibleForFollowup);

        var source = new StringBuilder();
        source.AppendLine("using System;");
        source.AppendLine("using System.Collections.Concurrent;");
        source.AppendLine("using System.Runtime.InteropServices;");
        source.AppendLine("namespace BlitzCS.NativeUserLibBindings;");
        source.AppendLine("public static class DirectUserLibs");
        source.AppendLine("{");
        if (nativeRuntimeFileName is not null)
        {
            source.AppendLine($"    private static readonly global::BlitzCS.BinaryCompiler.Runtime.NativeBlitzCommandLibrary NativeLibrary = global::BlitzCS.BinaryCompiler.Runtime.NativeBlitzCommandLibrary.For(typeof(DirectUserLibs).Assembly, \"{Escape(Path.GetFileName(nativeRuntimeFileName))}\", \"{Escape(nativeRuntimeSha256!)}\");");
        }
        if (emitManagedLeaseHelper)
        {
            source.AppendLine("""
                private struct ManagedPointerLease : IDisposable
                {
                    private GCHandle handle;
                    private byte[]? buffer;
                    private Action<byte[]>? writeBack;
                    public nint Address { get; private set; }

                    public static ManagedPointerLease Acquire(int value)
                    {
                        if (value == 0)
                            return default;

                        if (value < 0
                            && AppContext.GetData("__BlitzCS.LegacyDevicePointerResolver") is Func<int, (bool Handled, nint Address)> deviceResolver)
                        {
                            var resolved = deviceResolver(value);
                            if (resolved.Handled)
                                return new ManagedPointerLease { Address = resolved.Address };
                        }

                        if (value < 0
                            && AppContext.GetData("__BlitzCS.ObjectBuffers") is ConcurrentDictionary<int, (byte[] Bytes, Action<byte[]> WriteBack)> objects
                            && objects.TryRemove(value, out var obj))
                        {
                            return Pin(obj.Bytes, obj.WriteBack);
                        }

                        if (value > 0
                            && AppContext.GetData("__BlitzCS.BankPointerResolver") is Func<int, (bool Found, byte[] Bytes, Action<byte[]> WriteBack)> resolver)
                        {
                            var resolved = resolver(value);
                            if (resolved.Found)
                                return Pin(resolved.Bytes, resolved.WriteBack);
                        }

                        return new ManagedPointerLease
                        {
                            Address = nint.Size == 4 ? unchecked((nint)unchecked((uint)value)) : (nint)value
                        };
                    }

                    private static ManagedPointerLease Pin(byte[] bytes, Action<byte[]> writeBack)
                    {
                        var pinnedBytes = bytes.Length > 0 ? bytes : new byte[4];
                        var gcHandle = GCHandle.Alloc(pinnedBytes, GCHandleType.Pinned);
                        return new ManagedPointerLease
                        {
                            handle = gcHandle,
                            buffer = bytes.Length > 0 ? bytes : null,
                            writeBack = bytes.Length > 0 ? writeBack : null,
                            Address = gcHandle.AddrOfPinnedObject()
                        };
                    }

                    public void Complete()
                    {
                        if (writeBack is not null && buffer is not null)
                            writeBack(buffer);
                    }

                    public void Dispose()
                    {
                        if (handle.IsAllocated)
                            handle.Free();
                    }
                }
            """);
        }
        if (emitManagedFollowupHelper)
        {
            source.AppendLine("""
                [DllImport("kernel32.dll")]
                private static extern nint VirtualAlloc(nint lpAddress, nuint dwSize, uint flAllocationType, uint flProtect);
                [DllImport("kernel32.dll")]
                private static extern nint GetCurrentProcess();
                [DllImport("kernel32.dll")]
                private static extern int FlushInstructionCache(nint hProcess, nint lpBaseAddress, nuint dwSize);

                private static readonly ConcurrentDictionary<string, nint> LoadedFollowupLibraries = new(StringComparer.OrdinalIgnoreCase);
                private static readonly ConcurrentDictionary<(int DeclIndex, nint NativeFn, nint TargetThunk), Delegate> FollowupTrampolineCache = new();
                private static readonly object FollowupAllocGate = new();
                private static nint followupPage;
                private static int followupOffset;
                private const int FollowupPageSize = 4096;

                private static bool TryResolveNativeExport(string dllName, string entryPoint, out nint exportPtr)
                {
                    exportPtr = 0;
                    if (nint.Size != 4 || !OperatingSystem.IsWindows())
                        return false;
                    var handle = LoadedFollowupLibraries.GetOrAdd(dllName, static name =>
                        NativeLibrary.TryLoad(name, typeof(DirectUserLibs).Assembly,
                            DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.SafeDirectories,
                            out var loaded) ? loaded : 0);
                    if (handle == 0)
                        return false;
                    return NativeLibrary.TryGetExport(handle, entryPoint, out exportPtr)
                        || NativeLibrary.TryGetExport(handle, entryPoint + "A", out exportPtr);
                }

                private static nint AllocateTrampolineX86(nint nativeFn, nint targetThunk, int argCount)
                {
                    var pushBytes = 0;
                    for (var idx = argCount - 1; idx >= 0; idx--)
                        pushBytes += (8 + idx * 4) <= 127 ? 3 : 6;
                    var totalSize = 3 + pushBytes + 15 + 3 + (argCount == 0 ? 1 : 3);
                    var alignedSize = (totalSize + 15) & ~15;

                    nint stubAddr;
                    lock (FollowupAllocGate)
                    {
                        if (followupPage == 0 || followupOffset + alignedSize > FollowupPageSize)
                        {
                            var allocSize = (nuint)Math.Max(FollowupPageSize, alignedSize);
                            followupPage = VirtualAlloc(0, allocSize, 0x3000, 0x40);
                            if (followupPage == 0)
                                throw new InvalidOperationException("Failed to allocate executable page for native userlib call-site trampoline.");
                            followupOffset = 0;
                        }
                        stubAddr = followupPage + followupOffset;
                        followupOffset += alignedSize;
                    }

                    var code = new byte[totalSize];
                    var pos = 0;
                    code[pos++] = 0x55; // push ebp
                    code[pos++] = 0x89; code[pos++] = 0xE5; // mov ebp, esp
                    for (var idx = argCount - 1; idx >= 0; idx--)
                    {
                        var disp = 8 + idx * 4;
                        if (disp <= 127)
                        {
                            code[pos++] = 0xFF; code[pos++] = 0x75; code[pos++] = (byte)disp;
                        }
                        else
                        {
                            code[pos++] = 0xFF; code[pos++] = 0xB5;
                            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(pos, 4), disp);
                            pos += 4;
                        }
                    }

                    // call nativeFn
                    code[pos++] = 0xE8;
                    var nativeNextIp = stubAddr + pos + 4;
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(pos, 4), unchecked((int)(nativeFn - nativeNextIp)));
                    pos += 4;

                    // jmp +5 over the follow-up call
                    code[pos++] = 0xE9;
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(pos, 4), 5);
                    pos += 4;

                    // call targetThunk (never directly executed because jmp +5 skips it)
                    code[pos++] = 0xE8;
                    var targetNextIp = stubAddr + pos + 4;
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(pos, 4), unchecked((int)(targetThunk - targetNextIp)));
                    pos += 4;

                    code[pos++] = 0x89; code[pos++] = 0xEC; // mov esp, ebp
                    code[pos++] = 0x5D; // pop ebp
                    if (argCount == 0)
                    {
                        code[pos++] = 0xC3; // ret
                    }
                    else
                    {
                        code[pos++] = 0xC2; // ret imm16
                        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(pos, 2), (ushort)(argCount * 4));
                        pos += 2;
                    }

                    Marshal.Copy(code, 0, stubAddr, totalSize);
                    _ = FlushInstructionCache(GetCurrentProcess(), stubAddr, (nuint)totalSize);
                    return stubAddr;
                }
            """);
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
            var useManagedPointerMarshaling = nativeRuntimeFileName is null && marshalManagedPointers;
            var useNativePointerMarshaling = nativeRuntimeFileName is not null || useManagedPointerMarshaling;
            var pointers = useNativePointerMarshaling
                ? decl.PointerParameters?.Select((isPointer, index) => (isPointer, index)).Where(item => item.isPointer).Select(item => item.index).ToArray() ?? []
                : Array.Empty<int>();
            var pointerSet = pointers.ToHashSet();

            var paramList = string.Join(", ", decl.ParameterTypes.Select((t, idx) =>
                useManagedPointerMarshaling && pointerSet.Contains(idx)
                    ? $"nint a{idx}"
                    : t == ExternalValueType.String
                        ? $"[MarshalAs(UnmanagedType.LPStr)] string a{idx}"
                        : $"{CsType(t)} a{idx}"));
            var argList = string.Join(", ", decl.ParameterTypes.Select((_, idx) => $"a{idx}"));

            source.AppendLine($"    [DllImport(\"{dllName}\", EntryPoint = \"{entryPoint}\", CallingConvention = {convention}, ExactSpelling = {(exactSpelling ? "true" : "false")}, CharSet = CharSet.Ansi)]");
            if (decl.ReturnType == ExternalValueType.String)
                source.AppendLine("    [return: MarshalAs(UnmanagedType.LPStr)]");
            source.AppendLine($"    private static extern {returnType} PInvoke_{i}({paramList});");
            var wrapperName = BinaryBindingGenerator.MethodName(decl.BasicName);
            var wrapperParams = string.Join(", ", decl.ParameterTypes.Select((t, idx) => $"{CsType(t)} a{idx}"));
            if (pointers.Length == 0)
            {
                source.AppendLine($"    public static {returnType} {wrapperName}({wrapperParams}) => PInvoke_{i}({argList});");
            }
            else if (nativeRuntimeFileName is not null)
            {
                var pinvokeArgs = string.Join(", ", decl.ParameterTypes.Select((_, idx) => pointerSet.Contains(idx)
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
            else
            {
                var managedPinvokeArgs = string.Join(", ", decl.ParameterTypes.Select((_, idx) => pointerSet.Contains(idx)
                    ? $"ptr{idx}"
                    : $"a{idx}"));
                source.AppendLine($"    public static {returnType} {wrapperName}({wrapperParams})");
                source.AppendLine("    {");
                AppendManagedPointerLeaseBlock(source, pointers, $"PInvoke_{i}({managedPinvokeArgs})", decl.ReturnType);
                source.AppendLine("    }");
            }

            if (useManagedPointerMarshaling && IsEligibleForFollowup(decl))
            {
                source.AppendLine("    [UnmanagedFunctionPointer(CallingConvention.StdCall)]");
                source.AppendLine($"    private delegate {returnType} FollowupDelegate_{i}({paramList});");
                var followupParams = wrapperParams.Length == 0 ? "nint __targetThunk" : $"nint __targetThunk, {wrapperParams}";
                source.AppendLine($"    public static {returnType} {wrapperName}__Followup({followupParams})");
                source.AppendLine("    {");
                source.AppendLine($"        if (TryResolveNativeExport(\"{dllName}\", \"{entryPoint}\", out var __nativeFn))");
                source.AppendLine("        {");
                source.AppendLine($"            var __del = (FollowupDelegate_{i})FollowupTrampolineCache.GetOrAdd(({i}, __nativeFn, __targetThunk), static key => Marshal.GetDelegateForFunctionPointer<FollowupDelegate_{i}>(AllocateTrampolineX86(key.NativeFn, key.TargetThunk, {decl.ParameterTypes.Count})));");
                if (pointers.Length == 0)
                {
                    source.AppendLine(decl.ReturnType == ExternalValueType.Void
                        ? $"            __del({argList}); return;"
                        : $"            return __del({argList});");
                }
                else
                {
                    var delArgs = string.Join(", ", decl.ParameterTypes.Select((_, idx) => pointerSet.Contains(idx) ? $"ptr{idx}" : $"a{idx}"));
                    AppendManagedPointerLeaseBlock(source, pointers, $"__del({delArgs})", decl.ReturnType, "            ");
                    if (decl.ReturnType == ExternalValueType.Void)
                        source.AppendLine("            return;");
                }
                source.AppendLine("        }");
                source.AppendLine(decl.ReturnType == ExternalValueType.Void
                    ? $"        {wrapperName}({argList});"
                    : $"        return {wrapperName}({argList});");
                source.AppendLine("    }");
            }
        }

        source.AppendLine("}");
        return source.ToString();
    }

    private static bool IsEligibleForFollowup(UserLibFunctionDeclaration decl) =>
        decl.ReturnType is ExternalValueType.Void or ExternalValueType.Integer or ExternalValueType.Float
        && decl.ParameterTypes.All(p => p is ExternalValueType.Integer or ExternalValueType.Float);

    private static void AppendManagedPointerLeaseBlock(
        StringBuilder source,
        int[] pointers,
        string invocation,
        ExternalValueType returnType,
        string indent = "        ")
    {
        for (var pi = 0; pi < pointers.Length; pi++)
        {
            var pIdx = pointers[pi];
            var matchExpr = new StringBuilder();
            for (var prev = pi - 1; prev >= 0; prev--)
            {
                var prevIdx = pointers[prev];
                if (matchExpr.Length > 0) matchExpr.Append(" || ");
                matchExpr.Append($"a{pIdx} == a{prevIdx}");
            }
            if (matchExpr.Length == 0)
            {
                source.AppendLine($"{indent}using var p{pIdx} = ManagedPointerLease.Acquire(a{pIdx});");
                source.AppendLine($"{indent}var ptr{pIdx} = p{pIdx}.Address;");
            }
            else
            {
                source.AppendLine($"{indent}var dup{pIdx} = a{pIdx} != 0 && ({matchExpr});");
                source.AppendLine($"{indent}using var p{pIdx} = dup{pIdx} ? default : ManagedPointerLease.Acquire(a{pIdx});");
                var fallbackAddr = $"p{pIdx}.Address";
                for (var prev = pi - 1; prev >= 0; prev--)
                {
                    var prevIdx = pointers[prev];
                    fallbackAddr = $"a{pIdx} == a{prevIdx} ? ptr{prevIdx} : ({fallbackAddr})";
                }
                source.AppendLine($"{indent}var ptr{pIdx} = a{pIdx} != 0 ? ({fallbackAddr}) : p{pIdx}.Address;");
            }
        }
        if (returnType == ExternalValueType.Void)
        {
            source.AppendLine($"{indent}{invocation};");
            foreach (var pointer in pointers)
                source.AppendLine($"{indent}p{pointer}.Complete();");
        }
        else
        {
            source.AppendLine($"{indent}var result = {invocation};");
            foreach (var pointer in pointers)
                source.AppendLine($"{indent}p{pointer}.Complete();");
            source.AppendLine($"{indent}return result;");
        }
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
