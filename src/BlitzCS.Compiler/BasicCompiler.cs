namespace BlitzCS.Compiler;

/// <summary>Compiles the documented console subset of BlitzBasic into standalone C# source.</summary>
public static class BasicCompiler
{
    public static string Compile(string source, string sourcePath) => Compile(source, sourcePath, null);

    /// <summary>Checks lexical and parser syntax only; successful validation does not imply semantic validity.</summary>
    public static void ValidateSyntax(string source, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var tokens = new Lexer(source, sourcePath).Tokenize();
        _ = new Parser(tokens, sourcePath, new IncludeResolver(sourcePath)).Parse();
    }

    /// <summary>Checks BASIC semantics against declared external signatures without requiring implementations.</summary>
    public static void ValidateSemantics(string source, string sourcePath, ExternalFunctionRegistry? externals = null)
        => _ = CheckSemantics(source, sourcePath, externals);

    /// <summary>Checks semantics and returns external calls whose declared signatures lack implementations.</summary>
    public static IReadOnlyList<UnboundExternalCall> CheckSemantics(string source, string sourcePath, ExternalFunctionRegistry? externals = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var tokens = new Lexer(source, sourcePath).Tokenize();
        var syntax = new Parser(tokens, sourcePath, new IncludeResolver(sourcePath)).Parse();
        if (externals != null)
            externals = externals.WithoutOverridableApplicationFunctions(syntax.OfType<Function>().Select(f => Primitive.Name(f.Name)));
        var analysis = new SemanticAnalysis(sourcePath, externals);
        _ = analysis.Analyze(syntax);
        return Array.AsReadOnly(analysis.UnboundExternalCalls.ToArray());
    }

    public static string Compile(string source, string sourcePath, ExternalFunctionRegistry? externals) =>
        Compile(source, sourcePath, externals, out _);

    /// <summary>Compiles BASIC and reports the main source and every resolved Include input, including empty files.</summary>
    public static string Compile(string source, string sourcePath, ExternalFunctionRegistry? externals,
        out IReadOnlyList<string> sourcePaths) =>
        CompileCore(source, sourcePath, externals, out sourcePaths, hosted: false);

    /// <summary>Emits BlitzProgram.Run(CancellationToken) for a host that owns the process.
    /// BASIC loops observe cancellation and End unwinds the program, even inside a function.</summary>
    public static string CompileHosted(string source, string sourcePath, ExternalFunctionRegistry? externals,
        out IReadOnlyList<string> sourcePaths) =>
        CompileCore(source, sourcePath, externals, out sourcePaths, hosted: true);

    private static string CompileCore(string source, string sourcePath, ExternalFunctionRegistry? externals,
        out IReadOnlyList<string> sourcePaths, bool hosted)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var tokens = new Lexer(source, sourcePath).Tokenize();
        var includes = new IncludeResolver(sourcePath);
        var syntax = new Parser(tokens, sourcePath, includes).Parse();
        // A host supplies a broad default catalog. Prefer functions already defined by the game.
        if (externals != null)
        {
            var appFunctions = syntax.OfType<Function>().Select(f => Primitive.Name(f.Name));
            externals = hosted
                ? externals.WithoutApplicationFunctions(appFunctions)
                : externals.WithoutOverridableApplicationFunctions(appFunctions);
        }
        var analysis = new SemanticAnalysis(sourcePath, externals);
        var program = analysis.Analyze(syntax);
        if (analysis.UnboundExternalCalls.FirstOrDefault() is { } unbound)
            throw new BasicDiagnosticException(unbound.SourcePath, unbound.Line, unbound.Column,
                unbound.MissingImplementationMessage);
        sourcePaths = Array.AsReadOnly(new[] { Path.GetFullPath(sourcePath) }.Concat(includes.SourcePaths).ToArray());
        return CSharpEmitter.Emit(program, sourcePath, hosted);
    }
}

public sealed class BasicDiagnosticException : Exception
{
    public string SourcePath { get; }
    public int Line { get; }
    public int Column { get; }
    public string? Code { get; }

    public BasicDiagnosticException(string sourcePath, int line, int column, string message, string? code = null)
        : base(code is null ? $"{sourcePath}({line},{column}): {message}" : $"{sourcePath}({line},{column}): {code}: {message}")
    {
        SourcePath = sourcePath;
        Line = line;
        Column = column;
        Code = code;
    }
}
