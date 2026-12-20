using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BlitzCS.Compiler;

// Compile-time symbol binding only: module code is never loaded or executed here.
internal sealed class CSharpBridge
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("The host runtime does not expose platform references."))
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray());
    private readonly CSharpCompilation compilation;
    private readonly string sourcePath;

    internal CSharpBridge(IReadOnlyList<Statement> statements, string sourcePath, ExternalFunctionRegistry? externals = null)
    {
        this.sourcePath = sourcePath;
        var source = new StringBuilder();
        foreach (var module in statements.OfType<CSharp>().Where(c => c.IsModule)) source.AppendLine(module.Code);
        source.AppendLine("public static partial class BB {");
        // Shapes of BB.Types and BB.Arrays, so modules that use them bind; members are not needed for call resolution.
        source.AppendLine("public static partial class Types {");
        foreach (var type in statements.OfType<TypeDeclaration>())
            source.AppendLine($"public sealed class @{type.Name} {{ }}");
        source.AppendLine("}");
        foreach (var global in statements.OfType<Declaration>().Where(d => d.IsGlobal && d.Bound is null))
            source.AppendLine($"internal static {Primitive.CSharp(Primitive.Type(global.Name))} @{Primitive.Name(global.Name)};");
        foreach (var function in statements.OfType<Function>())
            source.AppendLine($"internal static {Primitive.CSharp(Primitive.Type(function.Name))} @{Primitive.Name(function.Name)}({string.Join(",", function.Parameters.Select((p,i) => $"{Primitive.CSharp(Primitive.Type(p))} v{i}"))}) => default;");
        source.AppendLine("}");
        compilation = CSharpCompilation.Create("BlitzBridgeProbe", [CSharpSyntaxTree.ParseText(source.ToString(), new CSharpParseOptions(LanguageVersion.CSharp14))], References.Value.Concat((externals?.ReferencePaths ?? []).Select(path => MetadataReference.CreateFromFile(path))),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    internal IrCall Bind(Call call, IReadOnlyList<IrExpression> arguments)
    {
        BasicDiagnosticException Error(string message) => new(call.Position.File ?? sourcePath, call.Position.Line, call.Position.Column, message);
        if (arguments.Any(a => a.Type.IsVector)) throw Error("Blitz arrays cannot cross the C# bridge; pass their elements.");
        // Typed defaults deliberately prevent C# constant-expression narrowing and null overload ambiguity.
        var source = $"internal static class __BlitzProbe {{ static void Probe() {{ global::{call.Name}({string.Join(",", arguments.Select(a => a.Type == ValueType.Null ? "null" : $"default({Primitive.CSharp(a.Type)})"))}); }} }}";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var probe = compilation.AddSyntaxTrees(tree);
        var invocation = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var model = probe.GetSemanticModel(tree);
        var within = model.GetEnclosingSymbol(invocation.SpanStart)!.ContainingType;
        var candidates = model.GetMemberGroup(invocation.Expression).OfType<IMethodSymbol>()
            .Where(method => method.IsStatic && !method.IsGenericMethod &&
                probe.IsSymbolAccessibleWithin(method, within) &&
                method.Parameters.Length == arguments.Count &&
                method.Parameters.All(p => p.RefKind == RefKind.None && !p.IsParams))
            .Select(method => (Method: method, Costs: method.Parameters.Select((p, i) =>
            {
                var type = Map(p.Type);
                return type == arguments[i].Type ? 0
                    : arguments[i].Type == ValueType.Null && type?.IsObject == true ? 0
                    : arguments[i].Type == ValueType.Integer && type == ValueType.Float ? 1 : 2;
            }).ToArray()))
            .Where(candidate => candidate.Costs.All(cost => cost < 2)).ToArray();
        // An overload wins only if it is no worse in every argument and better in one.
        // Summing promotions would incorrectly pick a winner for incomparable signatures.
        var best = candidates.Where(candidate => !candidates.Any(other =>
            other.Costs.Zip(candidate.Costs).All(pair => pair.First <= pair.Second) &&
            other.Costs.Zip(candidate.Costs).Any(pair => pair.First < pair.Second))).ToArray();
        if (best.Length > 1) throw Error($"Ambiguous C# static call '{call.Name}' for the supplied argument types.");
        if (best.Length == 0)
        {
            var detail = string.Join(" ", model.GetDiagnostics(invocation.Span).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
            throw Error($"Cannot resolve C# static call '{call.Name}'. Expected an accessible non-generic static method with exact Integer/Float/String/BB.Types arguments or Integer-to-Float promotion; use Int, Float or Str explicitly. {detail}");
        }
        var method = best[0].Method;
        var converted = new IrExpression[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            var type = Map(method.Parameters[i].Type);
            if (type is null || type != arguments[i].Type && !(arguments[i].Type == ValueType.Integer && type == ValueType.Float)
                && !(arguments[i].Type == ValueType.Null && type.Value.IsObject))
                throw Error($"C# call '{call.Name}' accepts exact Integer/Float/String/BB.Types arguments or Integer-to-Float promotion; use Int, Float or Str explicitly.");
            converted[i] = arguments[i].Type == type.Value ? arguments[i]
                : arguments[i].Type == ValueType.Null ? new IrObjectOperation("null", type.Value, null, "")
                : new IrConvert(arguments[i], type.Value);
        }
        // A void method is a statement: binding refuses its use as a value.
        var result = method.ReturnsVoid ? ValueType.Void : MapReadable(method.ReturnType);
        if (result is null) throw Error($"C# call '{call.Name}' returns unsupported type '{method.ReturnType.ToDisplayString()}'; expected int, float, string or a BB.Types class.");
        return new(call.Name, converted, true, result.Value);
    }

    internal IrCSharpMember BindMemberRead(CSharpMemberAccess access)
    {
        BasicDiagnosticException Error(string message) => new(access.Position.File ?? sourcePath, access.Position.Line, access.Position.Column, message);
        var (probe, within, symbolInfo, diagnostics) = ProbeMember(access.Name);
        var symbol = symbolInfo.Symbol ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);
        if (symbol is IFieldSymbol field)
        {
            if (!field.IsStatic) throw Error($"C# field '{access.Name}' must be static to access via CS::.");
            if (!probe.IsSymbolAccessibleWithin(field, within))
                throw Error($"Cannot access C# field '{access.Name}': member is not accessible.");
            var type = MapReadable(field.Type);
            if (type is null)
                throw Error($"C# member '{access.Name}' has unsupported type '{field.Type.ToDisplayString()}'; expected int, float, string or a BB.Types class.");
            return new IrCSharpMember(access.Name, type.Value);
        }
        if (symbol is IPropertySymbol prop)
        {
            if (!prop.IsStatic) throw Error($"C# property '{access.Name}' must be static to access via CS::.");
            if (prop.IsIndexer || !probe.IsSymbolAccessibleWithin(prop, within))
                throw Error($"Cannot access C# property '{access.Name}': member is not accessible.");
            if (prop.GetMethod is null || !probe.IsSymbolAccessibleWithin(prop.GetMethod, within))
                throw Error($"C# property '{access.Name}' does not have an accessible getter.");
            var type = MapReadable(prop.Type);
            if (type is null)
                throw Error($"C# member '{access.Name}' has unsupported type '{prop.Type.ToDisplayString()}'; expected int, float, string or a BB.Types class.");
            return new IrCSharpMember(access.Name, type.Value);
        }
        if (symbol is IMethodSymbol || symbolInfo.CandidateSymbols.OfType<IMethodSymbol>().Any())
            throw Error($"C# member '{access.Name}' is a method; add '()' to call it via CS::.");
        if (symbolInfo.CandidateSymbols.OfType<IFieldSymbol>().Any(f => !f.IsStatic)
            || symbolInfo.CandidateSymbols.OfType<IPropertySymbol>().Any(p => !p.IsStatic))
            throw Error($"C# member '{access.Name}' must be static to access via CS::.");
        var detail = string.Join(" ", diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
        throw Error($"Cannot resolve C# static field or property '{access.Name}'. Expected an accessible static field, constant, or readable property in <?cs module ?>. {detail}");
    }

    internal IrCSharpMemberAssign BindMemberWrite(CSharpMemberAssignment assignment, IrExpression value)
    {
        BasicDiagnosticException Error(string message) => new(assignment.Position.File ?? sourcePath, assignment.Position.Line, assignment.Position.Column, message);
        if (value.Type.IsVector) throw Error("Blitz arrays cannot cross the C# bridge; pass their elements.");
        var (probe, within, symbolInfo, diagnostics) = ProbeMember(assignment.Target.Name);
        var symbol = symbolInfo.Symbol ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);
        ITypeSymbol targetSymbolType;
        if (symbol is IFieldSymbol field)
        {
            if (!field.IsStatic) throw Error($"C# field '{assignment.Target.Name}' must be static to assign via CS::.");
            if (!probe.IsSymbolAccessibleWithin(field, within))
                throw Error($"Cannot assign C# field '{assignment.Target.Name}': member is not accessible.");
            if (field.IsConst || field.IsReadOnly)
                throw Error($"C# field '{assignment.Target.Name}' is read-only or constant and cannot be assigned.");
            targetSymbolType = field.Type;
        }
        else if (symbol is IPropertySymbol prop)
        {
            if (!prop.IsStatic) throw Error($"C# property '{assignment.Target.Name}' must be static to assign via CS::.");
            if (prop.IsIndexer || !probe.IsSymbolAccessibleWithin(prop, within))
                throw Error($"Cannot assign C# property '{assignment.Target.Name}': member is not accessible.");
            if (prop.SetMethod is null || prop.SetMethod.IsInitOnly || !probe.IsSymbolAccessibleWithin(prop.SetMethod, within))
                throw Error($"C# property '{assignment.Target.Name}' does not have an accessible setter.");
            targetSymbolType = prop.Type;
        }
        else if (symbolInfo.CandidateSymbols.OfType<IFieldSymbol>().Any(f => !f.IsStatic)
            || symbolInfo.CandidateSymbols.OfType<IPropertySymbol>().Any(p => !p.IsStatic))
        {
            throw Error($"C# member '{assignment.Target.Name}' must be static to assign via CS::.");
        }
        else
        {
            var detail = string.Join(" ", diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
            throw Error($"Cannot resolve writable C# static field or property '{assignment.Target.Name}'. Expected an accessible mutable static field or settable property in <?cs module ?>. {detail}");
        }
        var targetType = Map(targetSymbolType);
        if (targetType is null)
            throw Error($"C# member '{assignment.Target.Name}' has unsupported type '{targetSymbolType.ToDisplayString()}'; expected int, float, string or a BB.Types class.");
        IrExpression converted;
        if (value.Type == targetType.Value)
            converted = value;
        else if (value.Type == ValueType.Null && targetType.Value.IsObject)
            converted = new IrObjectOperation("null", targetType.Value, null, "");
        else if (value.Type == ValueType.Integer && targetType.Value == ValueType.Float)
            converted = new IrConvert(value, ValueType.Float);
        else
            throw Error($"C# assignment to '{assignment.Target.Name}' expects exact {targetType.Value} (or Integer-to-Float promotion); use Int, Float or Str explicitly.");
        return new IrCSharpMemberAssign(assignment.Target.Name, converted, assignment.Position);
    }

    private (CSharpCompilation Probe, INamedTypeSymbol Within, SymbolInfo SymbolInfo, System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics) ProbeMember(string name)
    {
        var source = $"internal static class __BlitzProbe {{ static void Probe() {{ _ = global::{name}; }} }}";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var probe = compilation.AddSyntaxTrees(tree);
        var assignment = tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>().Single();
        var memberExpr = assignment.Right;
        var model = probe.GetSemanticModel(tree);
        var within = model.GetEnclosingSymbol(memberExpr.SpanStart)!.ContainingType;
        var symbolInfo = model.GetSymbolInfo(memberExpr);
        return (probe, within, symbolInfo, model.GetDiagnostics(memberExpr.Span));
    }

    private static ValueType? MapReadable(ITypeSymbol type)
    {
        var result = Map(type);
        // Preserve the bridge's safe integral widening without accepting double/bool/object.
        if (type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char)
            result = ValueType.Integer;
        return result;
    }

    private static ValueType? Map(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Int32 => ValueType.Integer,
        SpecialType.System_Single => ValueType.Float,
        SpecialType.System_String => ValueType.String,
        // A BASIC Type instance: BB.Types.<name>.
        _ when type is INamedTypeSymbol { ContainingType: { Name: "Types", ContainingType: { Name: "BB", ContainingType: null } } } named
            && named.ContainingNamespace.IsGlobalNamespace => ValueType.Object(named.Name),
        _ => null
    };
}
